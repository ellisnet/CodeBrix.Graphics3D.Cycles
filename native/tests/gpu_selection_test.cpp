// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
// The GPU selection rule (native/src/gpu_selection.h) with made-up GPUs and a made-up sysfs folder; no GPU is used.
#include "gpu_selection.h"
#include <iostream>
#ifdef __linux__
#include <unistd.h>
#endif
using namespace cbc;
static int checks=0,failures=0;
#define CHECK(ok) do{checks++;if(!(ok)){failures++;std::cerr<<"FAILED line "<<__LINE__<<": " #ok "\n";}}while(0)
template<class F> static std::string error_of(F f){try{f();}catch(const std::invalid_argument &e){return e.what();}return "";}
static GpuFacts gpu(const char *address,bool discrete,bool known,std::vector<std::string> displays={}){
  GpuFacts g;g.name="GPU";g.address=address;g.discrete=discrete;g.displays_known=known;g.displays=std::move(displays);return g;}
static GpuFacts software(){GpuFacts g;g.name="llvmpipe";g.software=true;g.displays_known=true;return g;}

int main(){
  // Addresses.
  CHECK(normalize_gpu_address("02:00.0")=="0000:02:00.0");
  CHECK(normalize_gpu_address(" 0000:0A:00.1 ")=="0000:0a:00.1");
  CHECK(normalize_gpu_address("10000:02:00.0")=="10000:02:00.0");
  CHECK(normalize_gpu_address("Registry:00000001000004A2")=="registry:00000001000004a2");
  CHECK(normalize_gpu_address("02:00")=="02:00");
  CHECK(normalize_gpu_address("02:00.0x")=="02:00.0x");
  // Lists.
  CHECK(parse_gpu_list("").empty()&&parse_gpu_list("  ").empty());
  CHECK((parse_gpu_list("02:00.0, 0000:06:00.0")==std::vector<std::string>{"0000:02:00.0","0000:06:00.0"}));
  CHECK(!error_of([]{parse_gpu_list("02:00.0,");}).empty());
  CHECK(error_of([]{parse_gpu_list("02:00.0,0000:02:00.0");}).find("twice")!=std::string::npos);
  // Two identical cards, the first one listed drives the monitor, and a software adapter.
  const std::vector<GpuFacts> two={gpu("0000:06:00.0",true,true,{"DP-10"}),gpu("0000:02:00.0",true,true),software()};
  CHECK(choose_gpu(two).index==1&&choose_gpu(two).reason=="drives no display");
  CHECK(choose_gpu(two,"0000:02:00.0").index==1);
  CHECK(choose_gpu(two,"0000:06:00.0").index==0);  // The display GPU, because it was named.
  CHECK(error_of([&]{choose_gpu(two,"0000:03:00.0");}).find("0000:06:00.0")!=std::string::npos);
  // One GPU needs no facts.
  CHECK(choose_gpu({gpu("",false,false),software()}).index==0);
  CHECK(choose_gpu({software(),gpu("0000:00:02.0",false,true,{"eDP-1"})}).index==1);
  // Every card drives a display: the lowest address.
  CHECK(choose_gpu({gpu("0000:06:00.0",true,true,{"DP-1"}),gpu("0000:02:00.0",true,true,{"DP-2"})}).index==1);
  // Several spares: the lowest address.
  CHECK(choose_gpu({gpu("0000:09:00.0",true,true),gpu("0000:06:00.0",true,true,{"DP-1"}),gpu("0000:02:00.0",true,true)}).index==2);
  // An integrated GPU without a monitor does not displace a discrete GPU with one, nor the reverse.
  CHECK(choose_gpu({gpu("0000:00:02.0",false,true),gpu("0000:01:00.0",true,true,{"DP-1"})}).index==1);
  CHECK(choose_gpu({gpu("0000:00:02.0",false,true,{"eDP-1"}),gpu("0000:01:00.0",true,true)}).index==1);
  // An unknown display state counts as a display.
  CHECK(choose_gpu({gpu("0000:02:00.0",true,false),gpu("0000:06:00.0",true,true)}).index==1);
  CHECK(choose_gpu({gpu("",true,false),gpu("",true,false)}).index==0);
  // Software adapters are never picked.
  CHECK(!error_of([]{choose_gpu({software()});}).empty());
  CHECK(!error_of([]{choose_gpu({});}).empty());
#ifdef __linux__
  namespace fs=std::filesystem;
  const fs::path root=fs::temp_directory_path()/("cbc-gpu-selection-"+std::to_string(::getpid()));fs::create_directories(root/"drm");
  const auto card=[&](const std::string &name,const std::string &address){fs::create_directories(root/"pci"/address);fs::create_directories(root/"drm"/name);
    fs::create_directory_symlink(root/"pci"/address,root/"drm"/name/"device");};
  const auto connector=[&](const std::string &name,const char *status){fs::create_directories(root/"drm"/name);std::ofstream(root/"drm"/name/"status")<<status<<"\n";};
  card("card0","0000:02:00.0");card("card1","0000:06:00.0");card("card10","0000:0a:00.0");
  connector("card0-DP-1","disconnected");connector("card1-DP-10","connected");connector("card1-DP-11","disconnected");connector("card10-DP-1","connected");
  std::vector<std::string> displays;
  CHECK(read_linux_displays(root/"drm","0000:02:00.0",displays)&&displays.empty());
  CHECK((read_linux_displays(root/"drm","0000:06:00.0",displays)&&displays==std::vector<std::string>{"DP-10"}));
  CHECK((read_linux_displays(root/"drm","0000:0a:00.0",displays)&&displays==std::vector<std::string>{"DP-1"}));
  CHECK(!read_linux_displays(root/"drm","0000:03:00.0",displays));
  CHECK(!read_linux_displays(root/"missing","0000:02:00.0",displays));
  fs::create_directories(root/"drm/card0-DP-2");  // A connector whose status cannot be read: unknown.
  CHECK(!read_linux_displays(root/"drm","0000:02:00.0",displays));
  fs::remove_all(root);
#endif
  std::cout<<"{\"passed\":"<<(failures?"false":"true")<<",\"checks\":"<<checks<<",\"failures\":"<<failures<<"}\n";
  return failures?1:0;
}
