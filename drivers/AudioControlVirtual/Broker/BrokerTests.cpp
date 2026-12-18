#include "Trust.h"
#include "ConnectionProof.h"
#include <mutex>
#include <thread>
#include <atomic>
#include <Windows.h>
#include <fcntl.h>
#include <io.h>
#include <cstdio>
#include <cstdlib>
#include <algorithm>
#include <array>

using namespace ac;
static unsigned checks;
#define CHECK(test) do { ++checks; if(!(test)){std::fprintf(stderr,"line %d: %s\n",__LINE__,#test);std::abort();} } while(false)

struct FakeDriver {
    Ring ring{};
    uint64_t now=1000000, epoch=0, completed=0, nonzero=0, peak=0;
    uint64_t instance=GetCurrentProcessId();
    unsigned opens=0,closes=0;
    bool opened=false;
    FakeDriver(){ring.SetRunning(true);}
    bool Open(){if(opened)return false;opened=true;++opens;ring.Open();return true;}
    void Close(){if(opened){ring.Close();opened=false;++closes;}}
    void Advance(uint64_t value){
        now=value;
        if(!epoch)epoch=now;
        if(now<epoch){ring.Observe(now);return;}
        uint64_t due=(now-epoch)/Period;
        if(due>completed){
            uint8_t output[PacketBytes]{};
            ring.Capture(output,now,due-completed-1);
            for(unsigned i=0;i<PacketBytes;i+=2){
                int sample=static_cast<int16_t>(Read(output+i,2));
                if(sample)++nonzero;
                peak=(std::max)(peak,static_cast<uint64_t>(std::abs(sample)));
            }
            completed=due;
        }
    }
    bool Call(Operation op,const uint8_t* input,uint32_t length,uint8_t (&output)[StatusBytes]){
        if(!opened||ring.Exchange(op,input,length,now,false)!=Ok)return false;
        ring.Status(output,instance,completed*Frames,now);
        return true;
    }
};
static std::array<uint8_t,PipeRequestBytes> MessageBytes(Operation op,uint64_t generation=0,
    uint64_t sequence=0,uint64_t now=0,uint32_t frames=0,bool silent=false){
    std::array<uint8_t,PipeRequestBytes> b{};
    Write(b.data(),4,op);auto h=b.data()+4;
    Write(h,2,Version);Write(h+2,2,HeaderBytes);Write(h+4,4,silent?1:0);
    Write(h+8,8,generation);Write(h+16,8,sequence);Write(h+24,8,now);
    Write(h+32,8,frames?now+MaxAge:0);Write(h+40,4,frames);Write(h+44,4,silent?0:frames*2);
    if(!silent&&frames<=Frames)std::fill(h+HeaderBytes,h+HeaderBytes+frames*2,uint8_t(0x42));
    return b;
}
static bool Zero(const uint8_t* b,size_t n){return std::all_of(b,b+n,[](uint8_t v){return v==0;});}
static void PolicyTests(){
    ConsoleAccount account{};
    WTSINFOEX_LEVEL1_W info{};
    info.SessionId=2;info.SessionState=WTSActive;info.SessionFlags=WTS_SESSIONSTATE_UNLOCK;
    CHECK(!account.Matches(info,2));
    wcscpy_s(account.user,L"Usuario");wcscpy_s(account.domain,L"VM");
    wcscpy_s(info.UserName,L"usuario");wcscpy_s(info.DomainName,L"vm");
    CHECK(account.Matches(info,2));
    CHECK(!account.Matches(info,0)&&!account.Matches(info,3));
    info.SessionFlags=WTS_SESSIONSTATE_LOCK;
    CHECK(!account.Matches(info,2));
    info.SessionFlags=WTS_SESSIONSTATE_UNLOCK;info.SessionState=WTSDisconnected;
    CHECK(!account.Matches(info,2));
    info.SessionState=WTSActive;wcscpy_s(info.UserName,L"Otro");
    CHECK(!account.Matches(info,2));
    wcscpy_s(info.UserName,L"usuario");wcscpy_s(info.DomainName,L"Otro");
    CHECK(!account.Matches(info,2));

    uint8_t s[StatusBytes]{};
    Write(s,2,Version);Write(s+2,2,StatusBytes);Write(s+4,4,3);
    Write(s+8,8,1);Write(s+16,8,1);Write(s+40,8,1);
    Write(s+96,8,1+RouteLease);Write(s+104,8,1+ProducerLease);
    for(unsigned credits=0;credits<=2*Frames;credits+=Frames){
        Write(s+24,4,credits);
        for(unsigned pending=0;pending<=2*Frames+1;++pending){
            Write(s+28,4,pending);
            CHECK(ValidStatus(s)==(pending>=2-credits/Frames&&pending+credits<=2*Frames));
        }
    }
    Write(s+24,8,2*Frames);CHECK(ValidStatus(s));
    Write(s+104,8,2+ProducerLease);CHECK(!ValidStatus(s));
    Write(s+104,8,1+ProducerLease);Write(s+96,8,UINT64_MAX);CHECK(!ValidStatus(s));
}
static void ProofTests(){
    BYTE key[ac::ProofBytes]{},request[8+ac::ProofBytes]={1,0,0,0,1,2,3,4};
    for(unsigned i=0;i<sizeof(key);++i)key[i]=BYTE(i);
    constexpr BYTE tag[]={0xc8,0xee,0xe4,0x5d,0x7b,0x12,0x65,0x8f,0x35,0x1e,0xd5,0x99,0x5c,0x07,0x52,0xd1,
        0xd2,0x18,0x83,0x30,0x5b,0x92,0x25,0x92,0xe5,0x5c,0x3a,0x50,0x0a,0xa8,0x8a,0x32};
    memcpy(request+8,tag,sizeof(tag));
    ConnectionProof proof;
    CHECK(proof.Initialize(key,sizeof(key))&&proof.Verify(request,sizeof(request)));
    for(auto byte:key)CHECK(byte==0);
    CHECK(!proof.Verify(request,sizeof(request))); // replay
    for(unsigned scenario=0;scenario<8;++scenario){
        ConnectionProof other;
        BYTE alternate[sizeof(key)];
        for(unsigned i=0;i<sizeof(key);++i)alternate[i]=BYTE(i);
        if(scenario==0)alternate[0]^=1;
        CHECK(other.Initialize(alternate,sizeof(alternate)));
        BYTE input[sizeof(request)];
        memcpy(input,request,sizeof(input));
        if(scenario==1)input[0]^=1;
        if(scenario==3)input[7]^=1;
        if(scenario==4)input[sizeof(input)-1]^=1;
        DWORD length=sizeof(input);
        if(scenario==2)--length;
        if(scenario==5)length=ac::ProofBytes;
        if(scenario==6)length=ac::AuthenticatedRequestBytes+1;
        CHECK(!other.Verify(scenario==7?nullptr:input,length));
        CHECK(!other.Verify(request,sizeof(request))); // even a valid first MAC cannot resume
    }
    ConnectionProof invalid;
    CHECK(!invalid.Initialize(key,sizeof(key)-1));
    CHECK(!invalid.Initialize(key,sizeof(key)));
    ConnectionProof duplicate;
    CHECK(duplicate.Initialize(key,sizeof(key)));
    key[0]=1;
    CHECK(!duplicate.Initialize(key,sizeof(key))&&key[0]==0);
}
// Simulates the exclusively opened kernel control object with separate clients.
struct ExclusiveFake : FakeDriver {
    std::atomic<bool>& busy;
    explicit ExclusiveFake(std::atomic<bool>& gate):busy(gate){}
    bool Open(){
        bool expected=false;
        if(!busy.compare_exchange_strong(expected,true))return false;
        if(FakeDriver::Open())return true;
        busy=false;
        return false;
    }
    void Close(){if(opened){FakeDriver::Close();busy=false;}}
};
static void ConcurrentConnections(){
    auto query=MessageBytes(Query),arm=MessageBytes(Arm);
    for(unsigned i=0;i<300;++i){
        std::atomic<bool> busy=false;
        std::atomic<unsigned> arrived=0;
        ExclusiveFake a(busy),b(busy);
        bool acquired[2]{},armed[2]{};
        auto attempt=[&](ExclusiveFake& device,unsigned slot){
            BrokerSession<ExclusiveFake> session(device);
            uint8_t reply[PipeReplyBytes]{};
            acquired[slot]=session.Exchange(true,query.data(),52,reply);
            ++arrived;
            while(arrived.load()!=2)std::this_thread::yield();
            if(acquired[slot])armed[slot]=session.Exchange(true,arm.data(),52,reply);
            session.Close();
        };
        std::thread first(attempt,std::ref(a),0),second(attempt,std::ref(b),1);
        first.join();second.join();
        CHECK(acquired[0]!=acquired[1]&&armed[0]==acquired[0]&&armed[1]==acquired[1]);
        CHECK(!busy&&a.opens==a.closes&&b.opens==b.closes);
        BrokerSession<ExclusiveFake> recovery(a);
        uint8_t reply[PipeReplyBytes]{};
        CHECK(recovery.Exchange(true,query.data(),52,reply));
        CHECK(recovery.Exchange(true,arm.data(),52,reply));
    }
}
static void Tests(){
    ProofTests();
    ConcurrentConnections();
    PolicyTests();
    FakeDriver device;
    uint8_t reply[PipeReplyBytes]{};
    auto query=MessageBytes(Query),arm=MessageBytes(Arm);
    {
        BrokerSession<FakeDriver> session(device);
        CHECK(!session.Exchange(false,query.data(),52,reply));
        CHECK(Read(reply,4)==Unauthorized&&Zero(reply+4,StatusBytes)&&device.opens==0);
    }
    {
        BrokerSession<FakeDriver> session(device);
        CHECK(!session.Exchange(true,arm.data(),52,reply)&&Read(reply,4)==InvalidAttempt);
        CHECK(device.opens==0);
    }
    {
        BrokerSession<FakeDriver> session(device);
        CHECK(session.Exchange(true,query.data(),52,reply));
        CHECK(!session.Exchange(true,query.data(),52,reply));
        CHECK(!device.opened&&Read(reply,4)==InvalidAttempt&&Zero(reply+4,StatusBytes));
    }
    for(unsigned scenario=0;scenario<8;++scenario){
        device.Advance(device.now+100*Period);
        BrokerSession<FakeDriver> session(device);
        CHECK(session.Exchange(true,query.data(),52,reply));
        CHECK(Read(reply+4,2)==Version&&Read(reply+6,2)==StatusBytes);
        CHECK(session.Exchange(true,arm.data(),52,reply));
        auto generation=Read(reply+20,8);
        CHECK(generation&&Read(reply+28,4)==960);
        auto block=MessageBytes(Submit,generation,1,device.now,Frames);
        CHECK(session.Exchange(true,block.data(),PipeRequestBytes,reply));
        CHECK(device.ring.queued==Frames);
        switch(scenario){
        case 0: CHECK(!session.Exchange(false,query.data(),52,reply));break;
        case 1: CHECK(!session.Exchange(true,block.data(),PipeRequestBytes-1,reply));break;
        case 2: CHECK(!session.Exchange(true,block.data(),PipeRequestBytes,reply));break;
        case 3: CHECK(!session.Exchange(true,arm.data(),52,reply));break;
        case 4: {
            auto second=MessageBytes(Submit,generation,2,device.now,Frames);
            CHECK(session.Exchange(true,second.data(),PipeRequestBytes,reply));
            auto third=MessageBytes(Submit,generation,3,device.now,Frames);
            CHECK(!session.Exchange(true,third.data(),PipeRequestBytes,reply));
            break;
        }
        case 5: {
            auto stale=MessageBytes(Submit,generation+1,2,device.now,Frames);
            CHECK(!session.Exchange(true,stale.data(),PipeRequestBytes,reply));break;
        }
        case 6: session.Close();break;
        case 7: {
            auto revoke=MessageBytes(Revoke,generation);
            CHECK(session.Exchange(true,revoke.data(),52,reply)&&!device.ring.armed);
            CHECK(!session.Exchange(true,arm.data(),52,reply));break;
        }
        }
        CHECK(device.ring.queued==0&&!device.ring.armed);
        auto samples=device.nonzero;
        device.Advance(device.now+Period);
        CHECK(device.nonzero==samples);
    }
    for(unsigned i=0;i<1000;++i){
        device.Advance(device.now+Period);
        BrokerSession<FakeDriver> session(device);
        CHECK(session.Exchange(true,query.data(),52,reply));
        CHECK(session.Exchange(true,arm.data(),52,reply));
        auto generation=Read(reply+20,8);
        auto block=MessageBytes(Submit,generation,1,device.now,Frames);
        CHECK(session.Exchange(true,block.data(),PipeRequestBytes,reply));
        session.Close();
        CHECK(!device.ring.armed&&device.ring.queued==0);
    }
    CHECK(device.opens==device.closes);
    std::printf("PASS: %u assertions, 1000 disconnect cycles, 300 concurrent owner races, proof/auth/malformed/replay/generation/backpressure/revoke.\n",checks);
}
// Offline test process only. The envelope carries a simulated clock and message size.
// The production service has neither this entry point nor any PCM read operation.
static int Worker(bool authenticated){
    if(_setmode(_fileno(stdin),_O_BINARY)<0||_setmode(_fileno(stdout),_O_BINARY)<0)return 1;
    FakeDriver driver;
    BrokerSession<FakeDriver> session(driver);
    ConnectionProof proof;
    bool first=true;
    uint8_t envelope[12],request[AuthenticatedRequestBytes],response[PipeReplyBytes+40];
    while(std::fread(envelope,1,sizeof(envelope),stdin)==sizeof(envelope)){
        uint64_t time=Read(envelope,8);
        uint32_t length=static_cast<uint32_t>(Read(envelope+8,4));
        if(length>sizeof(request)||std::fread(request,1,length,stdin)!=length)return 2;
        driver.Advance(time);
        uint8_t reply[PipeReplyBytes];
        bool valid=true;
        if(authenticated){
            if(length<PipeHeader+HeaderBytes+ProofBytes)return 2;
            valid=first?Read(request,PipeHeader)==Query&&proof.Initialize(request+length-ProofBytes,ProofBytes)
                       :proof.Verify(request,length);
            length-=ProofBytes;
            first=false;
        }
        bool ok=session.Exchange(valid,request,length,reply);
        memcpy(response,reply,sizeof(reply));
        Write(response+PipeReplyBytes,8,driver.nonzero);
        Write(response+PipeReplyBytes+8,8,driver.peak);
        Write(response+PipeReplyBytes+16,8,driver.ring.accepted);
        Write(response+PipeReplyBytes+24,8,driver.ring.published);
        Write(response+PipeReplyBytes+32,8,driver.ring.dropped);
        SecureZeroMemory(request,sizeof(request));
        if(std::fwrite(response,1,sizeof(response),stdout)!=sizeof(response)||std::fflush(stdout)!=0)return 3;
        if(!ok)break;
    }
    return 0;
}
int main(int argc,char** argv){
    if(argc==2&&strcmp(argv[1],"--worker")==0)return Worker(false);
    if(argc==2&&strcmp(argv[1],"--worker-proof")==0)return Worker(true);
    Tests();return 0;
}
