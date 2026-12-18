#pragma once
#include <Windows.h>
#include <bcrypt.h>
#include "BrokerProtocol.h"

// The first authenticated query carries an ephemeral key. Later requests carry
// HMAC-SHA256(counter LE64 || request). The key is never returned in a reply.
// A failure consumes the connection. OS authentication is still mandatory.
class ConnectionProof final {
    BCRYPT_ALG_HANDLE algorithm=nullptr;
    BCRYPT_HASH_HANDLE hash=nullptr;
    uint64_t counter=0;
    bool terminal=false;
public:
    ConnectionProof()=default;
    ConnectionProof(const ConnectionProof&)=delete;
    ConnectionProof& operator=(const ConnectionProof&)=delete;
    ~ConnectionProof(){
        if(hash)BCryptDestroyHash(hash);
        if(algorithm)BCryptCloseAlgorithmProvider(algorithm,0);
    }
    // Consumes the caller's validated 32-byte trailer even on provider failure.
    bool Initialize(BYTE* key,DWORD length){
        if(!key||length!=ac::ProofBytes){terminal=true;return false;}
        bool ok=!terminal&&!algorithm&&BCryptOpenAlgorithmProvider(&algorithm,BCRYPT_SHA256_ALGORITHM,nullptr,
            BCRYPT_ALG_HANDLE_HMAC_FLAG)>=0 &&
            BCryptCreateHash(algorithm,&hash,nullptr,0,key,ac::ProofBytes,BCRYPT_HASH_REUSABLE_FLAG)>=0;
        SecureZeroMemory(key,ac::ProofBytes);
        terminal=!ok;
        return ok;
    }
    bool Verify(BYTE* request,DWORD length){
        if(terminal)return false;
        terminal=true;
        if(!request||!hash||counter==UINT64_MAX||length<=ac::ProofBytes||length>ac::AuthenticatedRequestBytes)return false;
        BYTE count[8],expected[ac::ProofBytes]{};
        ac::Write(count,8,++counter);
        DWORD body=length-ac::ProofBytes;
        bool ok=BCryptHashData(hash,count,sizeof(count),0)>=0 &&
            BCryptHashData(hash,request,body,0)>=0 &&
            BCryptFinishHash(hash,expected,sizeof(expected),0)>=0;
        BYTE difference=0;
        for(DWORD i=0;i<sizeof(expected);++i)difference|=expected[i]^request[body+i];
        SecureZeroMemory(expected,sizeof(expected));
        terminal=!ok||difference!=0;
        return !terminal;
    }
};
