// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
// The lock that keeps Cycles renders on one GPU apart (native/src/gpu_lock.h); no GPU is used. Threads stand for renders
// of one process and, on POSIX, forked processes for renders of several.
#include "gpu_lock.h"
#include <atomic>
#include <chrono>
#include <cstdio>
#include <thread>
#include <vector>
#ifndef _WIN32
#include <csignal>
#include <sys/wait.h>
#endif

static int failures=0;
static void check(bool ok,const char *what){if(!ok){++failures;std::fprintf(stderr,"FAILED: %s\n",what);}}
static void nap(int ms){std::this_thread::sleep_for(std::chrono::milliseconds(ms));}
static bool acquire_within(cbc::GpuLock &lock,int ms){for(int t=0;t<ms;t+=2){if(lock.try_acquire())return true;nap(2);}return false;}

int main(int argc,char **argv){
  using namespace cbc;
  // A made-up GPU of this run alone, so the test neither touches the lock of a real GPU nor meets another run of itself;
  // an address on the command line tests the lock of that GPU instead (nothing else may render on it).
#ifdef _WIN32
  const std::string mark=std::to_string(GetCurrentProcessId());
#else
  const std::string mark=std::to_string(getpid());
#endif
  const std::string address=argc>1?argv[1]:"test-"+mark,second="test-other-"+mark;
  // Which GPUs the automatic rule covers.
  check(gpu_shares_badly(0x1002,0x679e),"FirePro D500 (Tahiti)");
  check(gpu_shares_badly(0x1002,0x6613)&&gpu_shares_badly(0x1002,0x6660)&&gpu_shares_badly(0x1002,0x6818)&&gpu_shares_badly(0x1002,0x683f),"other first-generation GCN GPUs");
  check(!gpu_shares_badly(0x1002,0x6640)&&!gpu_shares_badly(0x1002,0x6658)&&!gpu_shares_badly(0x1002,0x67b0)&&!gpu_shares_badly(0x1002,0x73bf),"later AMD GPUs");
  check(!gpu_shares_badly(0x10de,0x679e)&&!gpu_shares_badly(0x8086,0x6800),"other vendors");
  check(gpu_lock_applies(GpuLockUse::Automatic,0x1002,0x679e)&&!gpu_lock_applies(GpuLockUse::Automatic,0x8086,0x4688),"automatic");
  check(gpu_lock_applies(GpuLockUse::Always,0x8086,0x4688)&&!gpu_lock_applies(GpuLockUse::Never,0x1002,0x679e),"always and never");
  check(parse_gpu_lock_use("")==GpuLockUse::Automatic&&parse_gpu_lock_use("auto")==GpuLockUse::Automatic&&
        parse_gpu_lock_use("always")==GpuLockUse::Always&&parse_gpu_lock_use("never")==GpuLockUse::Never,"environment values");
  bool refused=false;try{parse_gpu_lock_use("on");}catch(const std::invalid_argument&){refused=true;}check(refused,"unknown environment value");

  { // One at a time, in one process; another GPU is another lock.
    GpuLock a(address),b(address),other(second);
    check(a.try_acquire()&&a.held()&&a.try_acquire(),"a free GPU is taken at once");
    check(!b.try_acquire()&&!b.held(),"a second render does not get it");
    check(other.try_acquire(),"another GPU is free");
    a.release();check(b.try_acquire(),"the GPU is free again after release");
  }
  { // The queue: a render that waits goes before one that just had the GPU, and giving up frees the place.
    GpuLock a(address),b(address),c(address);
    check(a.try_acquire()&&!b.try_acquire(),"b waits for a");
    a.release();check(!a.try_acquire(),"a does not overtake b");
    check(b.try_acquire(),"b is next");check(!a.try_acquire()&&!c.try_acquire(),"a waits for b");
    a.release();b.release();check(c.try_acquire(),"a render that gave up holds nobody back");
  }
  { // Many threads: never two at once, and everybody gets a turn.
    std::atomic<int> inside{0},turns{0};std::atomic<bool> overlap{false};std::vector<std::thread> threads;
    for(int n=0;n<8;n++)threads.emplace_back([&]{for(int i=0;i<5;i++){GpuLock lock(address);
      if(!acquire_within(lock,20000))return;
      if(inside.fetch_add(1)!=0)overlap=true;
      nap(1);inside.fetch_sub(1);turns++;}});
    for(auto &t:threads)t.join();
    check(!overlap,"never two renders at once");check(turns==40,"every render gets its turn");
  }
#ifndef _WIN32
  { // Another process: excluded, and a killed one leaves nothing behind.
    int ready[2];check(pipe(ready)==0,"pipe");
    const pid_t child=fork();
    if(child==0){GpuLock lock(address);const char ok=lock.try_acquire()?'y':'n';(void)!write(ready[1],&ok,1);for(;;)pause();}
    char got=0;check(read(ready[0],&got,1)==1&&got=='y',"another process takes the GPU");
    GpuLock mine(address);check(!mine.try_acquire(),"this process is kept out");
    kill(child,SIGKILL);waitpid(child,nullptr,0);
    check(acquire_within(mine,1000),"a killed process releases the GPU");close(ready[0]);close(ready[1]);
  }
#endif
#ifndef _WIN32
  // The library leaves its lock files in place (removing one while another program opens it would break the lock).
  for(const std::string &made_up:{address,second})if(made_up.rfind("test-",0)==0){
    std::string file=GpuLock(made_up).path();unlink(file.c_str());unlink(file.replace(file.size()-5,5,"-queue.lock").c_str());}
#endif
  if(failures){std::fprintf(stderr,"%d checks failed\n",failures);return 1;}
  GpuLock lock(address);std::printf("{\"passed\":true,\"lock\":\"%s\"}\n",lock.path().c_str());return 0;
}
