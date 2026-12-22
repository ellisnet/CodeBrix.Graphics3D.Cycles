// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
#pragma once
// Which GPU a render uses on a machine that has several (native/host/ABI.md, "Choosing a GPU").
//
// THE RULE. A GPU the caller names is used, whether or not it drives a display. Without a name:
//   1. a discrete GPU before an integrated one (a slow integrated GPU is not picked only because no monitor is on it);
//   2. among those, a GPU that drives no display before one that does, so that a long render keeps off the GPU the
//      desktop is using;
//   3. then the lowest address.
// A GPU whose display state cannot be read counts as driving one. A software adapter is never picked by the rule.
//
// This header is the rule and the parsing only, without WebGPU, so that it can be tested with made-up GPUs
// (native/tests/gpu_selection_test.cpp). webgpu_device.cpp gathers the facts.
#include <algorithm>
#include <cctype>
#include <cstdint>
#include <cstdio>
#include <stdexcept>
#include <string>
#include <tuple>
#include <vector>
#ifdef __linux__
#include <filesystem>
#include <fstream>
#endif

namespace cbc {
struct GpuFacts {
  std::string name;
  // How the caller names the GPU: its PCI address ("0000:02:00.0"); on macOS "registry:" and the Metal registry id.
  // Empty when the platform gives none.
  std::string address;
  bool discrete=false,software=false;
  // Whether the display state could be read, and the connected displays when it could.
  bool displays_known=false; std::vector<std::string> displays;
  bool may_drive_display()const{return !software&&(!displays_known||!displays.empty());}
};
struct GpuChoice { size_t index=0; std::string reason; };

// "02:00.0", "0000:02:00.0" and upper case are one address; any other text is only trimmed and lowered.
inline std::string normalize_gpu_address(const std::string &text){
  size_t first=0,last=text.size();
  while(first<last&&std::isspace(static_cast<unsigned char>(text[first])))first++;
  while(last>first&&std::isspace(static_cast<unsigned char>(text[last-1])))last--;
  std::string s=text.substr(first,last-first);for(char &c:s)c=char(std::tolower(static_cast<unsigned char>(c)));
  unsigned domain=0,bus=0,device=0,function=0;int used=0;const int size=int(s.size());
  if(s.empty()||s.find_first_not_of("0123456789abcdef:.")!=std::string::npos)return s;
  const bool full=std::sscanf(s.c_str(),"%8x:%2x:%2x.%1x%n",&domain,&bus,&device,&function,&used)==4&&used==size;
  if(!full){domain=0;used=0;if(std::sscanf(s.c_str(),"%2x:%2x.%1x%n",&bus,&device,&function,&used)!=3||used!=size)return s;}
  char out[32];std::snprintf(out,sizeof(out),"%04x:%02x:%02x.%x",domain,bus,device,function);return out;
}
// A comma-separated list of GPUs; empty text is an empty list. Throws std::invalid_argument for an empty entry or a repeat.
inline std::vector<std::string> parse_gpu_list(const std::string &text){
  std::vector<std::string> list;
  if(text.find_first_not_of(" \t\r\n")==std::string::npos)return list;
  for(size_t at=0;;){
    const size_t comma=text.find(',',at);
    const std::string one=normalize_gpu_address(text.substr(at,comma==std::string::npos?std::string::npos:comma-at));
    if(one.empty())throw std::invalid_argument("The GPU list has an empty entry: '"+text+"'");
    if(std::find(list.begin(),list.end(),one)!=list.end())throw std::invalid_argument("The GPU list names "+one+" twice");
    list.push_back(one);
    if(comma==std::string::npos)return list;
    at=comma+1;
  }
}
inline std::string gpu_label(const GpuFacts &g){return g.address.empty()?g.name:g.address+" ("+g.name+")";}
// The GPU of the list the rule picks; WANTED is a normalized address, or empty for the automatic choice.
// Throws std::invalid_argument when it names no GPU of the list, or the list has no hardware GPU.
inline GpuChoice choose_gpu(const std::vector<GpuFacts> &gpus,const std::string &wanted={}){
  std::vector<size_t> order;for(size_t i=0;i<gpus.size();i++)if(!gpus[i].software)order.push_back(i);
  if(!wanted.empty()){
    std::string seen;
    for(size_t i:order){if(!gpus[i].address.empty()&&gpus[i].address==wanted)return {i,"requested"};
      seen+=(seen.empty()?"":", ")+gpu_label(gpus[i]);}
    throw std::invalid_argument("No GPU has the address "+wanted+" (GPUs: "+(seen.empty()?"none":seen)+")");
  }
  if(order.empty())throw std::invalid_argument("No hardware GPU");
  if(order.size()==1)return {order[0],"the only GPU"};
  const auto rank=[&](size_t i){const GpuFacts &g=gpus[i];return std::tuple(!g.discrete,g.may_drive_display(),g.address.empty(),g.address,i);};
  std::sort(order.begin(),order.end(),[&](size_t a,size_t b){return rank(a)<rank(b);});
  const GpuFacts &best=gpus[order[0]];
  return {order[0],!best.may_drive_display()?"drives no display":best.displays_known?"every GPU of its kind drives a display":
    "the display state could not be read"};
}
#ifdef __linux__
// The connected displays of the GPU at a PCI address, from sysfs: <drm>/cardN/device links to the PCI device and
// <drm>/cardN-<connector>/status says "connected" or not. False when the GPU has no card there.
inline bool read_linux_displays(const std::filesystem::path &drm,const std::string &address,std::vector<std::string> &displays){
  namespace fs=std::filesystem;std::error_code ec;std::string card;displays.clear();
  if(address.empty())return false;
  const auto is_card=[](const std::string &n){return n.size()>4&&n.compare(0,4,"card")==0&&n.find_first_not_of("0123456789",4)==std::string::npos;};
  for(fs::directory_iterator it(drm,ec),end;!ec&&it!=end;it.increment(ec)){
    const std::string name=it->path().filename().string();if(!is_card(name))continue;
    std::error_code link;const fs::path device=fs::canonical(it->path()/"device",link);
    if(!link&&normalize_gpu_address(device.filename().string())==address){card=name;break;}
  }
  if(card.empty())return false;
  bool complete=true;ec.clear();
  for(fs::directory_iterator it(drm,ec),end;!ec&&it!=end;it.increment(ec)){
    const std::string name=it->path().filename().string();if(name.compare(0,card.size()+1,card+"-")!=0)continue;
    std::ifstream file(it->path()/"status");std::string status;
    if(!(file>>status)){complete=false;continue;}
    if(status=="connected")displays.push_back(name.substr(card.size()+1));
  }
  std::sort(displays.begin(),displays.end());return !ec&&complete;
}
#endif
}
