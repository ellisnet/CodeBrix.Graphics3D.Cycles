// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
#pragma once
// One Cycles render on a GPU at a time (native/host/ABI.md, "One render on a GPU at a time").
//
// WHY. On AMD's first GCN cards (measured on two FirePro D500 with Mesa RADV) a render sometimes reads wrong data while
// anything else uses the same card: about 2 to 5 renders in 100 failed with several processes on one card, one in
// 141 beside another program, none in 876 alone (native/DEVICE.md). Cycles can at least keep its own renders apart.
//
// HOW. A lock the operating system holds for the process and releases when it ends in any way, a crash included:
//   Linux, a PCI GPU: flock on two of the GPU's own sysfs files, which every user can open and nothing else locks. No
//     file is created, and processes of all users of this system see the same lock.
//   Elsewhere: a file per GPU in the user's temporary folder (POSIX: flock; Windows: an exclusive open).
// Two renders in one process exclude each other too: every GpuLock opens the files itself.
//
// Two files, because a waiting render polls: a program that renders one frame after another would otherwise take the GPU
// back within microseconds, every time. The render that waits next holds the queue file, and a render may take the GPU
// only while it holds the queue file, so the next one in the queue gets the GPU before the last one gets it again.
//
// This header uses neither WebGPU nor Cycles; its test (native/tests/gpu_lock_test.cpp) uses no GPU.
#include <cstdint>
#include <cstdlib>
#include <stdexcept>
#include <string>
#include <utility>
#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#else
#include <cerrno>
#include <cstring>
#include <fcntl.h>
#include <sys/file.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

namespace cbc {
enum class GpuLockUse { Automatic=0,Always=1,Never=2 };
// The GPUs on which Automatic locks: AMD's first GCN generation, by PCI device id (Oland and Mars, Hainan and Sun,
// Tahiti, Pitcairn and Cape Verde, with their mobile and FirePro names).
inline bool gpu_shares_badly(uint32_t vendor,uint32_t device){
  if(vendor!=0x1002)return false;
  return (device>=0x6600&&device<=0x663f)||(device>=0x6660&&device<=0x667f)||(device>=0x6780&&device<=0x679f)||(device>=0x6800&&device<=0x683f);
}
inline const char *gpu_lock_use_name(GpuLockUse use){return use==GpuLockUse::Always?"always":use==GpuLockUse::Never?"never":"auto";}
// The value of CODEBRIX_CYCLES_GPU_LOCK. Throws std::invalid_argument for any other text.
inline GpuLockUse parse_gpu_lock_use(const std::string &text){
  if(text.empty()||text=="auto")return GpuLockUse::Automatic;
  if(text=="always")return GpuLockUse::Always;
  if(text=="never")return GpuLockUse::Never;
  throw std::invalid_argument("CODEBRIX_CYCLES_GPU_LOCK must be auto, always or never, not '"+text+"'");
}
inline bool gpu_lock_applies(GpuLockUse use,uint32_t vendor,uint32_t device){
  return use==GpuLockUse::Always||(use==GpuLockUse::Automatic&&gpu_shares_badly(vendor,device));
}

class GpuLock {
#ifdef _WIN32
  using File=HANDLE; static File none(){return INVALID_HANDLE_VALUE;}
  static void close_file(File f){CloseHandle(f);}
#else
  using File=int; static File none(){return -1;}
  static void close_file(File f){::close(f);}
#endif
  std::string card_path,queue_path; File card=none(),queue=none();
  static void drop(File &f){if(f!=none())close_file(std::exchange(f,none()));}
  // An address as part of a file name; a machine whose GPU has no address has one GPU.
  static std::string file_name(const std::string &address){
    std::string s=address.empty()?"gpu":"gpu-"+address;
    for(char &c:s)if(!((c>='0'&&c<='9')||(c>='a'&&c<='z')||(c>='A'&&c<='Z')||c=='-'))c='-';
    return s;
  }
#ifdef _WIN32
  static std::string last_error(){return "Windows error "+std::to_string(GetLastError());}
  void find_paths(const std::string &address){
    char folder[MAX_PATH+1];const DWORD n=GetTempPathA(MAX_PATH+1,folder);
    if(!n||n>MAX_PATH)throw std::runtime_error("no temporary folder ("+last_error()+")");
    const std::string base=std::string(folder,n)+"codebrix-cycles-"+file_name(address);card_path=base+".lock";queue_path=base+"-queue.lock";
  }
  // Opened without sharing: a second open fails until the first handle is closed, which the system does for a dead process.
  static bool take(const std::string &path,File &out){
    out=CreateFileA(path.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_ALWAYS,FILE_ATTRIBUTE_TEMPORARY|FILE_FLAG_DELETE_ON_CLOSE,nullptr);
    if(out!=INVALID_HANDLE_VALUE)return true;
    const DWORD error=GetLastError();
    // A file that is being deleted by the process that just closed it reports "access denied" for a moment.
    if(error==ERROR_SHARING_VIOLATION||error==ERROR_ACCESS_DENIED)return false;
    throw std::runtime_error("cannot open "+path+" ("+last_error()+")");
  }
#else
  void find_paths(const std::string &address){
#ifdef __linux__
    if(!address.empty()){
      const std::string device="/sys/bus/pci/devices/"+address;
      if(::access((device+"/device").c_str(),R_OK)==0&&::access((device+"/vendor").c_str(),R_OK)==0){
        card_path=device+"/device";queue_path=device+"/vendor";return;
      }
    }
#endif
    // The folder does not follow XDG_RUNTIME_DIR or TMPDIR: two programs of one user must agree on it. It must be the
    // user's own, because anyone can write to /tmp.
    const std::string folder="/tmp/codebrix-cycles-"+std::to_string(static_cast<unsigned long>(::getuid()));
    if(::mkdir(folder.c_str(),0700)!=0&&errno!=EEXIST)throw std::runtime_error("cannot create "+folder+" ("+std::strerror(errno)+")");
    struct stat info{};
    if(::lstat(folder.c_str(),&info)!=0||!S_ISDIR(info.st_mode)||info.st_uid!=::getuid()||(info.st_mode&(S_IWGRP|S_IWOTH)))
      throw std::runtime_error(folder+" is not a private folder of this user");
    card_path=folder+"/"+file_name(address)+".lock";queue_path=folder+"/"+file_name(address)+"-queue.lock";
  }
  static bool take(const std::string &path,File &out){
    const bool own=path.rfind("/tmp/",0)==0;
    const int file=own?open(path.c_str(),O_RDWR|O_CREAT|O_CLOEXEC|O_NOFOLLOW,0600):open(path.c_str(),O_RDONLY|O_CLOEXEC);
    if(file<0)throw std::runtime_error("cannot open "+path+" ("+std::strerror(errno)+")");
    int result;do result=::flock(file,LOCK_EX|LOCK_NB);while(result!=0&&errno==EINTR);
    if(result==0){out=file;return true;}
    const int error=errno;::close(file);
    if(error==EWOULDBLOCK)return false;
    throw std::runtime_error("cannot lock "+path+" ("+std::strerror(error)+")");
  }
#endif
 public:
  // Throws std::runtime_error when this system offers no place for the lock.
  explicit GpuLock(const std::string &address){find_paths(address);}
  GpuLock(const GpuLock&)=delete; GpuLock &operator=(const GpuLock&)=delete;
  ~GpuLock(){release();}
  // Takes the GPU if it is this render's turn; false while another render has it. Never waits: call it again until it
  // succeeds, and the place in the queue is kept between the calls. Throws std::runtime_error when a file fails.
  bool try_acquire(){
    if(card!=none())return true;
    if(queue==none()&&!take(queue_path,queue))return false;
    if(!take(card_path,card))return false;
    drop(queue);return true;
  }
  // Gives the GPU back, or the place in the queue.
  void release(){drop(queue);drop(card);}
  bool held()const{return card!=none();}
  const std::string &path()const{return card_path;}
};
}
