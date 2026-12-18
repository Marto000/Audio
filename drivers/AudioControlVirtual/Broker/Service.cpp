#include "Trust.h"
#include "../BrokerTransport.h"
#include <atomic>

static SERVICE_STATUS_HANDLE StatusHandle=nullptr;
static HANDLE StopEvent=nullptr, RevokeEvent=nullptr;
static std::atomic<ULONG> Epoch{};
static void SetState(DWORD state,DWORD error=NO_ERROR) {
    SERVICE_STATUS status{};
    status.dwServiceType=SERVICE_WIN32_OWN_PROCESS;
    status.dwCurrentState=state;
    status.dwWin32ExitCode=error;
    if(state==SERVICE_RUNNING)
        status.dwControlsAccepted=SERVICE_ACCEPT_STOP|SERVICE_ACCEPT_SHUTDOWN|SERVICE_ACCEPT_SESSIONCHANGE|SERVICE_ACCEPT_POWEREVENT;
    if(state==SERVICE_START_PENDING||state==SERVICE_STOP_PENDING){status.dwWaitHint=3000;status.dwCheckPoint=1;}
    SetServiceStatus(StatusHandle,&status);
}
static DWORD WINAPI Control(DWORD control,DWORD,LPVOID,LPVOID) {
    if(control==SERVICE_CONTROL_STOP||control==SERVICE_CONTROL_SHUTDOWN) {
        SetState(SERVICE_STOP_PENDING);
        SetEvent(StopEvent);
    }else if(control==SERVICE_CONTROL_SESSIONCHANGE||control==SERVICE_CONTROL_POWEREVENT) {
        ++Epoch;
        SetEvent(RevokeEvent);
    }else if(control==SERVICE_CONTROL_INTERROGATE) {
        return NO_ERROR;
    }else return ERROR_CALL_NOT_IMPLEMENTED;
    return NO_ERROR;
}

static bool Interrupted(ULONG epoch) {
    return Epoch.load()!=epoch || WaitForSingleObject(StopEvent,0)==WAIT_OBJECT_0 ||
        WaitForSingleObject(RevokeEvent,0)==WAIT_OBJECT_0;
}
// Every overlapped operation owns its event and stack OVERLAPPED until cancellation drains.
static bool FinishIo(HANDLE pipe,OVERLAPPED& work,BOOL done,DWORD error,DWORD timeout,DWORD& transferred) {
    if(!done && error!=ERROR_IO_PENDING)return false;
    if(!done){
        HANDLE waits[]={StopEvent,RevokeEvent,work.hEvent};
        DWORD wait=WaitForMultipleObjects(ARRAYSIZE(waits),waits,FALSE,timeout);
        if(wait!=WAIT_OBJECT_0+2){
            CancelIoEx(pipe,&work);
            GetOverlappedResult(pipe,&work,&transferred,TRUE);
            return false;
        }
    }
    return GetOverlappedResult(pipe,&work,&transferred,FALSE)!=FALSE;
}
static bool Connect(HANDLE pipe,HANDLE event) {
    OVERLAPPED work{};work.hEvent=event;
    ResetEvent(event);
    BOOL done=ConnectNamedPipe(pipe,&work);
    DWORD error=done?ERROR_SUCCESS:GetLastError(),transferred=0;
    if(!done&&error==ERROR_PIPE_CONNECTED)return true;
    return FinishIo(pipe,work,done,error,INFINITE,transferred);
}
static bool Transfer(HANDLE pipe,HANDLE event,bool writing,BYTE* bytes,DWORD capacity,DWORD& transferred,DWORD timeout) {
    OVERLAPPED work{};work.hEvent=event;
    ResetEvent(event);
    BOOL done=writing?WriteFile(pipe,bytes,capacity,nullptr,&work):ReadFile(pipe,bytes,capacity,nullptr,&work);
    DWORD error=done?ERROR_SUCCESS:GetLastError();
    return FinishIo(pipe,work,done,error,timeout,transferred);
}
struct Wipe {
    BYTE* bytes;
    size_t size;
    ~Wipe(){SecureZeroMemory(bytes,size);}
};
static void Connection(HANDLE pipe,HANDLE event,const std::wstring& directory,ULONG epoch) {
    ClientIdentity identity;
    ac::BrokerTransport device;
    ac::BrokerSession<ac::BrokerTransport> session(device);
    BYTE request[ac::PipeRequestBytes]{},reply[ac::PipeReplyBytes]{};
    Wipe requestWipe{request,sizeof(request)},replyWipe{reply,sizeof(reply)};
    bool first=true;
    while(!Interrupted(epoch)){
        DWORD size=0;
        if(!Transfer(pipe,event,false,request,sizeof(request),size,first?1000:100))break;
        bool authorized=identity.Verify(pipe,directory)&&!Interrupted(epoch);
        bool success=false;
        if(first&&authorized&&!ApprovedDriver(directory)){
            session.Close();
            memset(reply,0,sizeof(reply));
            ac::Write(reply,4,ac::Unavailable);
        }else success=session.Exchange(authorized&&!Interrupted(epoch),request,size,reply);
        bool revoke=size>=4&&ac::Read(request,4)==ac::Revoke;
        SecureZeroMemory(request,sizeof(request));
        if(Interrupted(epoch)){session.Close();break;}
        DWORD written=0;
        if(!Transfer(pipe,event,true,reply,sizeof(reply),written,100)||written!=sizeof(reply)||!success||revoke)break;
        first=false;
    }
    session.Close();
    SecureZeroMemory(request,sizeof(request));
    SecureZeroMemory(reply,sizeof(reply));
}
static DWORD Serve() {
    if(!ServiceIdentity()||!ProtectServiceProcess())return ERROR_ACCESS_DENIED;
    auto directory=InstallDirectory();
    wchar_t image[1024]{};
    DWORD size=GetModuleFileNameW(nullptr,image,ARRAYSIZE(image));
    if(directory.empty()||!size||size==ARRAYSIZE(image)||
       _wcsicmp(image,(directory+L"\\AudioControl.VirtualBroker.exe").c_str())!=0)return ERROR_ACCESS_DENIED;
    Handle binary(CreateFileW(image,READ_CONTROL|FILE_READ_ATTRIBUTES,FILE_SHARE_READ,nullptr,OPEN_EXISTING,
        FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
    if(!binary||!ProtectedObject(binary.Get()))return ERROR_ACCESS_DENIED;
    // The service SID gets server rights; interactive users get individual data and attribute
    // rights only. FILE_CREATE_PIPE_INSTANCE is deliberately absent from the client ACE.
    std::wstring acl=L"D:P(A;;GA;;;"+std::wstring(ac::ServiceSid)+L")(A;;RC;;;OW)(A;;0x0012018B;;;IU)";
    PSECURITY_DESCRIPTOR descriptor=nullptr;
    if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(acl.c_str(),SDDL_REVISION_1,&descriptor,nullptr))
        return GetLastError();
    SECURITY_ATTRIBUTES security={sizeof(security),descriptor,FALSE};
    Handle pipe(CreateNamedPipeW(ac::PipeName,PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE|FILE_FLAG_OVERLAPPED,
        PIPE_TYPE_MESSAGE|PIPE_READMODE_MESSAGE|PIPE_WAIT|PIPE_REJECT_REMOTE_CLIENTS,1,
        ac::PipeReplyBytes,ac::PipeRequestBytes,0,&security));
    DWORD error=pipe?NO_ERROR:GetLastError();
    LocalFree(descriptor);
    if(!pipe)return error;
    Handle event(CreateEventW(nullptr,TRUE,FALSE,nullptr));
    if(!event)return GetLastError();
    SetState(SERVICE_RUNNING);
    while(WaitForSingleObject(StopEvent,0)!=WAIT_OBJECT_0){
        ULONG epoch=Epoch.load();
        ResetEvent(RevokeEvent);
        if(Epoch.load()!=epoch)continue;
        if(Connect(pipe.Get(),event.Get())&&!Interrupted(epoch))
            Connection(pipe.Get(),event.Get(),directory,epoch);
        // Keep the first instance alive across attempts. Never flush a potentially dead client.
        DisconnectNamedPipe(pipe.Get());
    }
    return NO_ERROR;
}
static void WINAPI ServiceMain(DWORD,LPWSTR*) {
    Handle stop(CreateEventW(nullptr,TRUE,FALSE,nullptr)),revoke(CreateEventW(nullptr,TRUE,FALSE,nullptr));
    if(!stop||!revoke)return;
    StopEvent=stop.Get();RevokeEvent=revoke.Get();
    StatusHandle=RegisterServiceCtrlHandlerExW(ac::ServiceName,Control,nullptr);
    if(!StatusHandle)return;
    SetState(SERVICE_START_PENDING);
    DWORD result=ERROR_GEN_FAILURE;
    try{result=Serve();}catch(...){result=ERROR_GEN_FAILURE;}
    SetState(SERVICE_STOPPED,result);
}
int wmain() {
    if(!SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32))return ERROR_ACCESS_DENIED;
    SERVICE_TABLE_ENTRYW services[]={{const_cast<LPWSTR>(ac::ServiceName),ServiceMain},{nullptr,nullptr}};
    return StartServiceCtrlDispatcherW(services)?0:static_cast<int>(GetLastError());
}
