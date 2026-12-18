#pragma once
#include <Windows.h>
#include <sddl.h>
#include <aclapi.h>
#include <bcrypt.h>
#include <shlobj.h>
#include <wtsapi32.h>
#include <array>
#include <string>
#include "BrokerProtocol.h"

class Handle {
    HANDLE value=INVALID_HANDLE_VALUE;
public:
    Handle()=default;
    explicit Handle(HANDLE h):value(h){}
    ~Handle(){Reset();}
    Handle(const Handle&)=delete;
    Handle& operator=(const Handle&)=delete;
    HANDLE Get() const {return value;}
    HANDLE Take(){auto h=value;value=INVALID_HANDLE_VALUE;return h;}
    explicit operator bool() const {return value && value!=INVALID_HANDLE_VALUE;}
    void Reset(HANDLE h=INVALID_HANDLE_VALUE){if(*this)CloseHandle(value);value=h;}
};
template<class T> bool TokenValue(HANDLE token,TOKEN_INFORMATION_CLASS type,T& data) {
    DWORD bytes=0;
    return GetTokenInformation(token,type,&data,sizeof(data),&bytes)!=FALSE;
}
inline bool SameLuid(const LUID& a,const LUID& b){return a.LowPart==b.LowPart && a.HighPart==b.HighPart;}
inline bool SidIs(PSID sid,WELL_KNOWN_SID_TYPE type){return IsWellKnownSid(sid,type)!=FALSE;}

struct Identity {
    alignas(ULONG) BYTE sid[SECURITY_MAX_SID_SIZE]{};
    DWORD session=0;
    TOKEN_STATISTICS statistics{};
    bool Read(HANDLE token) {
        alignas(void*) BYTE user[sizeof(TOKEN_USER)+SECURITY_MAX_SID_SIZE]{};
        DWORD ignored=0;
        return GetTokenInformation(token,TokenUser,user,sizeof(user),&ignored) &&
            CopySid(sizeof(sid),sid,reinterpret_cast<TOKEN_USER*>(user)->User.Sid) &&
            TokenValue(token,TokenSessionId,session) && TokenValue(token,TokenStatistics,statistics);
    }
    PSID Sid() const {return const_cast<BYTE*>(sid);}
    bool Matches(const Identity& other) const {
        return session==other.session && SameLuid(statistics.AuthenticationId,other.statistics.AuthenticationId) &&
            EqualSid(Sid(),other.Sid());
    }
};
// A session number alone does not identify the console account. Resolve once
// per connection, then compare against WTS for each message.
struct ConsoleAccount {
    wchar_t user[256]{},domain[256]{};
    bool Resolve(PSID sid) {
        DWORD users=ARRAYSIZE(user),domains=ARRAYSIZE(domain);
        SID_NAME_USE kind{};
        return LookupAccountSidW(nullptr,sid,user,&users,domain,&domains,&kind) &&
            kind==SidTypeUser && user[0] && domain[0];
    }
    bool Matches(const WTSINFOEX_LEVEL1_W& info,DWORD session) const {
        return session!=0 && session!=MAXDWORD && info.SessionId==session &&
            info.SessionState==WTSActive && info.SessionFlags==WTS_SESSIONSTATE_UNLOCK &&
            user[0] && domain[0] && wcsnlen_s(info.UserName,ARRAYSIZE(info.UserName))<ARRAYSIZE(info.UserName) &&
            wcsnlen_s(info.DomainName,ARRAYSIZE(info.DomainName))<ARRAYSIZE(info.DomainName) &&
            CompareStringOrdinal(user,-1,info.UserName,-1,TRUE)==CSTR_EQUAL &&
            CompareStringOrdinal(domain,-1,info.DomainName,-1,TRUE)==CSTR_EQUAL;
    }
};
inline bool InteractiveSession(DWORD session,const ConsoleAccount& account) {
    if (!session || session==0xffffffff || session!=WTSGetActiveConsoleSessionId()) return false;
    LPWSTR raw=nullptr; DWORD size=0;
    if (!WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE,session,WTSSessionInfoEx,&raw,&size)) return false;
    bool result=false;
    if(size>=sizeof(WTSINFOEXW)) {
        auto info=reinterpret_cast<const WTSINFOEXW*>(raw);
        result=info->Level==1 && account.Matches(info->Data.WTSInfoExLevel1,session);
    }
    WTSFreeMemory(raw);
    return result;
}
inline bool ServiceIdentity() {
    HANDLE raw=nullptr;
    if (!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&raw)) return false;
    Handle token(raw);
    Identity id{};
    if (!id.Read(token.Get()) || id.session!=0 || !SidIs(id.Sid(),WinLocalServiceSid) || !IsTokenRestricted(token.Get()))
        return false;
    PSID sid=nullptr;
    if (!ConvertStringSidToSidW(ac::ServiceSid,&sid)) return false;
    // Restricted and enabled normal SID memberships are both required.
    alignas(void*) std::array<BYTE,8192> groups{};
    auto contains=[&](TOKEN_INFORMATION_CLASS type,bool enabled) {
        DWORD needed=0;
        if(!GetTokenInformation(token.Get(),type,groups.data(),static_cast<DWORD>(groups.size()),&needed))return false;
        auto list=reinterpret_cast<const TOKEN_GROUPS*>(groups.data());
        for(DWORD i=0;i<list->GroupCount;++i)
            if(EqualSid(list->Groups[i].Sid,sid) && (!enabled ||
                ((list->Groups[i].Attributes&SE_GROUP_ENABLED) && !(list->Groups[i].Attributes&SE_GROUP_USE_FOR_DENY_ONLY))))
                return true;
        return false;
    };
    bool valid=contains(TokenGroups,true)&&contains(TokenRestrictedSids,false);
    LocalFree(sid);
    return valid;
}
inline bool TrustedWriter(PSID sid) {
    if (SidIs(sid,WinLocalSystemSid)||SidIs(sid,WinBuiltinAdministratorsSid)) return true;
    // Windows Modules Installer may own protected Program Files objects.
    PSID installer=nullptr;
    if(!ConvertStringSidToSidW(L"S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464",&installer))return false;
    bool match=EqualSid(sid,installer)!=FALSE;
    LocalFree(installer);
    return match;
}
inline bool ProtectedObject(HANDLE file) {
    FILE_ATTRIBUTE_TAG_INFO info{};
    if(!GetFileInformationByHandleEx(file,FileAttributeTagInfo,&info,sizeof(info)) ||
       (info.FileAttributes&FILE_ATTRIBUTE_REPARSE_POINT))return false;
    PSID owner=nullptr; PACL dacl=nullptr; PSECURITY_DESCRIPTOR descriptor=nullptr;
    if(GetSecurityInfo(file,SE_FILE_OBJECT,OWNER_SECURITY_INFORMATION|DACL_SECURITY_INFORMATION,
        &owner,nullptr,&dacl,nullptr,&descriptor)!=ERROR_SUCCESS)return false;
    constexpr DWORD write=FILE_WRITE_DATA|FILE_APPEND_DATA|FILE_WRITE_EA|FILE_WRITE_ATTRIBUTES|
        FILE_DELETE_CHILD|DELETE|WRITE_DAC|WRITE_OWNER|GENERIC_WRITE|GENERIC_ALL;
    bool valid=owner&&dacl&&TrustedWriter(owner);
    for(DWORD i=0;valid&&i<dacl->AceCount;++i){
        PVOID raw=nullptr;
        if(!GetAce(dacl,i,&raw)){valid=false;break;}
        auto header=static_cast<PACE_HEADER>(raw);
        if(header->AceFlags&INHERIT_ONLY_ACE)continue;
        if(header->AceType==ACCESS_DENIED_ACE_TYPE)continue;
        if(header->AceType!=ACCESS_ALLOWED_ACE_TYPE){valid=false;break;}
        auto ace=static_cast<PACCESS_ALLOWED_ACE>(raw);
        if((ace->Mask&write)&&!TrustedWriter(&ace->SidStart))valid=false;
    }
    LocalFree(descriptor);
    return valid;
}
inline std::wstring InstallDirectory() {
    PWSTR programFiles=nullptr;
    if(FAILED(SHGetKnownFolderPath(FOLDERID_ProgramFiles,0,nullptr,&programFiles)))return {};
    std::wstring base(programFiles); CoTaskMemFree(programFiles);
    for(const auto& path:{base,base+L"\\AudioControl",base+L"\\AudioControl\\VirtualLab"}){
        Handle directory(CreateFileW(path.c_str(),READ_CONTROL|FILE_READ_ATTRIBUTES,
            FILE_SHARE_READ|FILE_SHARE_WRITE,nullptr,OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS|FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
        if(!directory||!ProtectedObject(directory.Get()))return {};
    }
    return base+L"\\AudioControl\\VirtualLab";
}
inline bool ReadHash(HANDLE file, BYTE (&hash)[32]) {
    LARGE_INTEGER size{};
    if(!GetFileSizeEx(file,&size)||size.QuadPart<1||size.QuadPart>64*1024*1024)return false;
    BCRYPT_ALG_HANDLE alg=nullptr; BCRYPT_HASH_HANDLE state=nullptr;
    if(BCryptOpenAlgorithmProvider(&alg,BCRYPT_SHA256_ALGORITHM,nullptr,0)<0)return false;
    bool ok=BCryptCreateHash(alg,&state,nullptr,0,nullptr,0,0)>=0;
    std::array<BYTE,4096> data{};
    DWORD count=0;
    while(ok) {
        if(!ReadFile(file,data.data(),static_cast<DWORD>(data.size()),&count,nullptr)){ok=false;break;}
        if(!count)break;
        ok=BCryptHashData(state,data.data(),count,0)>=0;
    }
    if(ok)ok=BCryptFinishHash(state,hash,sizeof(hash),0)>=0;
    if(state)BCryptDestroyHash(state);
    BCryptCloseAlgorithmProvider(alg,0);
    return ok;
}
inline bool ApprovedImage(HANDLE process,const std::wstring& directory) {
    wchar_t image[1024]{}; DWORD size=ARRAYSIZE(image);
    if(directory.empty()||!QueryFullProcessImageNameW(process,0,image,&size) ||
        _wcsicmp(image,(directory+L"\\AudioControl.App.exe").c_str())!=0)return false;
    // Admin-provisioned binary manifest; fixed order, exact size. No user-provided path.
    constexpr const wchar_t* files[]={L"AudioControl.App.exe",L"AudioControl.App.dll",L"AudioControl.Audio.dll",
        L"AudioControl.Core.dll",L"AudioControl.Infrastructure.dll",L"AudioControl.App.deps.json",
        L"AudioControl.App.runtimeconfig.json",L"NAudio.Core.dll",L"NAudio.Wasapi.dll",
        L"en\\AudioControl.App.resources.dll"};
    Handle resources(CreateFileW((directory+L"\\en").c_str(),READ_CONTROL|FILE_READ_ATTRIBUTES,
        FILE_SHARE_READ|FILE_SHARE_WRITE,nullptr,OPEN_EXISTING,
        FILE_FLAG_BACKUP_SEMANTICS|FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
    if(!resources||!ProtectedObject(resources.Get()))return false;
    Handle manifest(CreateFileW((directory+L"\\client.sha256").c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,
        OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
    LARGE_INTEGER length{};
    if(!manifest||!ProtectedObject(manifest.Get())||!GetFileSizeEx(manifest.Get(),&length)||
        length.QuadPart!=ARRAYSIZE(files)*32)return false;
    for(auto name:files){
        Handle file(CreateFileW((directory+L"\\"+name).c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,
            OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
        BYTE expected[32]{},actual[32]{};DWORD read=0;
        if(!file||!ProtectedObject(file.Get())||!ReadFile(manifest.Get(),expected,sizeof(expected),&read,nullptr)||
            read!=sizeof(expected)||!ReadHash(file.Get(),actual)||memcmp(expected,actual,32)!=0)return false;
    }
    return true;
}
inline bool ProtectServiceProcess() {
    // Pinning the service needs only query-limited and synchronize access. The owner-rights
    // ACE also removes implicit WRITE_DAC from other processes sharing LocalService.
    std::wstring acl=L"D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;"+std::wstring(ac::ServiceSid)+
        L")(A;;RC;;;OW)(A;;0x00101000;;;IU)";
    PSECURITY_DESCRIPTOR descriptor=nullptr;
    if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(acl.c_str(),SDDL_REVISION_1,&descriptor,nullptr))return false;
    PACL dacl=nullptr; BOOL present=FALSE,defaulted=FALSE;
    bool ok=GetSecurityDescriptorDacl(descriptor,&present,&dacl,&defaulted)&&present&&dacl&&
        SetSecurityInfo(GetCurrentProcess(),SE_KERNEL_OBJECT,DACL_SECURITY_INFORMATION|PROTECTED_DACL_SECURITY_INFORMATION,
            nullptr,nullptr,dacl,nullptr)==ERROR_SUCCESS;
    LocalFree(descriptor);
    return ok;
}
inline bool ApprovedDriver(const std::wstring& directory) {
    // The VM owner pins the exact accepted signed SYS in a protected 32-byte manifest.
    SC_HANDLE manager=OpenSCManagerW(nullptr,nullptr,SC_MANAGER_CONNECT);
    if(!manager)return false;
    SC_HANDLE driver=OpenServiceW(manager,L"AudioControlVirtual",SERVICE_QUERY_STATUS|SERVICE_QUERY_CONFIG);
    CloseServiceHandle(manager);
    if(!driver)return false;
    SERVICE_STATUS_PROCESS status{};
    alignas(void*) BYTE config[4096]{};
    DWORD needed=0;
    bool ok=QueryServiceStatusEx(driver,SC_STATUS_PROCESS_INFO,reinterpret_cast<BYTE*>(&status),sizeof(status),&needed)&&
        status.dwServiceType==SERVICE_KERNEL_DRIVER&&status.dwCurrentState==SERVICE_RUNNING&&
        QueryServiceConfigW(driver,reinterpret_cast<LPQUERY_SERVICE_CONFIGW>(config),sizeof(config),&needed);
    CloseServiceHandle(driver);
    if(!ok)return false;
    auto service=reinterpret_cast<const QUERY_SERVICE_CONFIGW*>(config);
    if(service->dwServiceType!=SERVICE_KERNEL_DRIVER||!service->lpBinaryPathName)return false;
    std::wstring path(service->lpBinaryPathName);
    wchar_t windows[MAX_PATH]{};
    UINT windowsLength=GetWindowsDirectoryW(windows,ARRAYSIZE(windows));
    if(!windowsLength||windowsLength>=ARRAYSIZE(windows))return false;
    constexpr wchar_t systemRoot[]=L"\\SystemRoot\\";
    if(path.size()>=ARRAYSIZE(systemRoot)-1&&_wcsnicmp(path.c_str(),systemRoot,ARRAYSIZE(systemRoot)-1)==0)
        path=std::wstring(windows)+L"\\"+path.substr(ARRAYSIZE(systemRoot)-1);
    if(path.rfind(L"\\??\\",0)==0||path.rfind(L"\\\\?\\",0)==0)path.erase(0,4);
    const auto base=std::wstring(windows)+L"\\System32\\DriverStore\\FileRepository\\";
    const std::wstring name=L"\\AudioControlVirtual.sys";
    if(path.size()<=base.size()+name.size()||_wcsnicmp(path.c_str(),base.c_str(),base.size())!=0||
        _wcsicmp(path.c_str()+path.size()-name.size(),name.c_str())!=0||
        path.find(L"..")!=std::wstring::npos)return false;
    const auto folder=path.substr(0,path.size()-name.size());
    const auto package=folder.substr(base.size());
    constexpr wchar_t prefix[]=L"audiocontrolvirtual.inf_amd64_";
    if(package.size()<=ARRAYSIZE(prefix)-1||_wcsnicmp(package.c_str(),prefix,ARRAYSIZE(prefix)-1)!=0||
        package.find_first_of(L"\\\\/")!=std::wstring::npos)return false;
    Handle folderHandle(CreateFileW(folder.c_str(),READ_CONTROL|FILE_READ_ATTRIBUTES,FILE_SHARE_READ|FILE_SHARE_WRITE,
        nullptr,OPEN_EXISTING,FILE_FLAG_BACKUP_SEMANTICS|FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
    Handle binary(CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
    Handle pin(CreateFileW((directory+L"\\driver.sha256").c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,
        OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
    BYTE expected[32]{},actual[32]{};DWORD read=0;LARGE_INTEGER length{};
    return folderHandle&&ProtectedObject(folderHandle.Get())&&binary&&ProtectedObject(binary.Get())&&
        pin&&ProtectedObject(pin.Get())&&GetFileSizeEx(pin.Get(),&length)&&length.QuadPart==sizeof(expected)&&
        ReadFile(pin.Get(),expected,sizeof(expected),&read,nullptr)&&read==sizeof(expected)&&
        ReadHash(binary.Get(),actual)&&memcmp(expected,actual,32)==0;
}
class ImpersonationGuard {
public:
    ~ImpersonationGuard() {
        // Never dispatch an IOCTL while impersonating, including exceptional exits.
        if(!RevertToSelf())RaiseFailFastException(nullptr,nullptr,0);
    }
};
class ClientIdentity {
    Handle process;
    Identity owner{};
    ConsoleAccount account{};
    ULONG pid=0,session=0;
public:
    bool Verify(HANDLE pipe,const std::wstring& directory) {
        ULONG currentPid=0,currentSession=0;
        if(!GetNamedPipeClientProcessId(pipe,&currentPid)||!GetNamedPipeClientSessionId(pipe,&currentSession)||
            !currentPid||!currentSession||currentSession!=WTSGetActiveConsoleSessionId()||
            !ImpersonateNamedPipeClient(pipe))return false;
        const bool first=!process;
        // The last message's token must match the pinned process's primary token.
        bool valid=false;
        {
            ImpersonationGuard impersonation;
            HANDLE raw=nullptr;
            if(OpenThreadToken(GetCurrentThread(),TOKEN_QUERY,TRUE,&raw)){
                Handle token(raw); Identity caller{};
                SECURITY_IMPERSONATION_LEVEL level{};
                if(caller.Read(token.Get())&&caller.session==currentSession&&
                   TokenValue(token.Get(),TokenImpersonationLevel,level)&&level==SecurityImpersonation &&
                   (!first || account.Resolve(caller.Sid())) && InteractiveSession(currentSession,account)){
                    if(!process){
                        Handle candidate(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION|SYNCHRONIZE,FALSE,currentPid));
                        HANDLE primaryRaw=nullptr;
                        if(candidate&&OpenProcessToken(candidate.Get(),TOKEN_QUERY,&primaryRaw)){
                            Handle primary(primaryRaw); Identity identity{};
                            if(identity.Read(primary.Get())&&identity.Matches(caller)&&
                               WaitForSingleObject(candidate.Get(),0)==WAIT_TIMEOUT){
                                process.Reset(candidate.Take());
                                owner=caller;pid=currentPid;session=currentSession;valid=true;
                            }
                        }
                    }else if(pid==currentPid&&session==currentSession&&owner.Matches(caller)&&
                             WaitForSingleObject(process.Get(),0)==WAIT_TIMEOUT){
                        HANDLE primaryRaw=nullptr;
                        if(OpenProcessToken(process.Get(),TOKEN_QUERY,&primaryRaw)){
                            Handle primary(primaryRaw);Identity identity{};
                            valid=identity.Read(primary.Get())&&identity.Matches(owner);
                        }
                    }
                }
            }
        }
        // Check installation files as the service, outside client impersonation.
        return valid && (!first || ApprovedImage(process.Get(),directory)) &&
            WaitForSingleObject(process.Get(),0)==WAIT_TIMEOUT &&
            WTSGetActiveConsoleSessionId()==currentSession;
    }
};
