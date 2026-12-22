// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
#include "device.h"
#include "device/dummy/device.h"
#include "fingerprint.h"
#include "wavefront.h"
#include <algorithm>
#include <array>
#include <chrono>
#include <cstdio>
#include <cstddef>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <stdexcept>
namespace ccl {
static constexpr char control_source[]=
#include "controls_shader.inc"
;
std::string controls_wgsl(){return control_source;}
static void require(bool ok,const char *message){if(!ok)throw std::runtime_error(message);}
static size_t aligned(size_t n){require(n<=UINT32_MAX-15,"WebGPU virtual address overflow");return (n+15)&~size_t(15);}
// The device id carries the address of the GPU the list was made for, so that the device opens that one: two cards of
// one model have the same name.
static constexpr char gpu_address_mark[]="#gpu=";
static std::string webgpu_gpu_address(const DeviceInfo &info){
  const size_t at=info.id.rfind(gpu_address_mark);return at==std::string::npos?std::string():info.id.substr(at+sizeof(gpu_address_mark)-1);
}
WebGPUDevice::WebGPUDevice(const DeviceInfo &i,Stats &s,Profiler &p,bool h):Device(i,s,p,h),gpu(pipeline_cache_wanted(),webgpu_gpu_address(i)){
#ifdef __ANDROID__
  // The unspecialized (every-handler) modules are a desktop A/B diagnostic. On
  // every Android test driver they crash the compiler or exhaust its memory
  // (Adreno 730 SIGSEGV, Adreno 640 and Intel Mesa 24.0.8 Scudo out of memory),
  // which ends the process; refuse before any pipeline compiles.
  if(specialization_mode_from_environment()!=SpecializationMode::Scene)
    throw std::runtime_error("CODEBRIX_CYCLES_SHADER_SPECIALIZATION=0 or =superset is a desktop-only diagnostic and is refused on Android: the unspecialized and superset shader modules crash or exhaust the Android Vulkan shader compilers. Unset it to use scene-specialized modules.");
#endif
  // Before anything compiles (pipeline_cache.h).
  pipeline_disk_cache.open(gpu);
  // The tier is decided before any pipeline is compiled (device_tier.h).
  select_tier();
  std::array<WGPUBindGroupLayoutEntry,2> entries{};
  for(unsigned n=0;n<2;n++){entries[n].binding=n;entries[n].visibility=WGPUShaderStage_Compute;
    entries[n].buffer.type=n?WGPUBufferBindingType_Uniform:WGPUBufferBindingType_Storage;}
  WGPUBindGroupLayoutDescriptor bd{};bd.entryCount=2;bd.entries=entries.data();gpu.push_scope();
  bind_layout=cbc::BindLayout(wgpuDeviceCreateBindGroupLayout(gpu.get(),&bd));gpu.pop_scope();
  WGPUPipelineLayoutDescriptor pd{};pd.bindGroupLayoutCount=1;pd.bindGroupLayouts=&bind_layout.value;gpu.push_scope();
  pipeline_layout=cbc::PipelineLayout(wgpuDeviceCreatePipelineLayout(gpu.get(),&pd));gpu.pop_scope();
  WGPUShaderSourceWGSL source{};source.chain.sType=WGPUSType_ShaderSourceWGSL;source.code={control_source,sizeof(control_source)-1};
  WGPUShaderModuleDescriptor sd{};sd.nextInChain=&source.chain;gpu.push_scope();
  cbc::Handle<WGPUShaderModule,wgpuShaderModuleRelease> shader(wgpuDeviceCreateShaderModule(gpu.get(),&sd));gpu.pop_scope();
  {PipelineDiskCache::Use cached(pipeline_disk_cache,control_source,"control");
   controls=gpu.pipeline(shader,pipeline_layout,"control",nullptr,-1,cached.cache(),cached.file());cached.compiled();}
  if((fingerprint=WebGPUFingerprint::instance())){
    fingerprint->adapter=adapter_report_json();fingerprint->driver=gpu.adapter_description;fingerprint->pipeline_cache=pipeline_disk_cache.report_json();{const std::string film=film_post_wgsl()+film_adaptive_wgsl()+film_volume_guiding_wgsl()+shadow_catcher_split_wgsl();fingerprint->shader_sources=production_shader_hash()+" "+oracle::sha256(film.data(),film.size());}
    cbc::note_diagnostic("fingerprint mode: nothing is rendered");
    if(fingerprint->kind==WebGPUFingerprint::Prefix)cbc::pipeline_creation_hook=[](const char *entry){auto *f=WebGPUFingerprint::instance();f->finish(entry);std::_Exit(0);};
  }
  error_word=allocate(16);zero(error_word,16);
  svm_stack_region=allocate(size_t(svm_stack_slots)*svm_stack_words*4);
  {const uint32_t header[]={svm_stack_region,svm_stack_slots};upload(error_word+4,header,sizeof(header));}
  // Diagnostic overrides (pipelines.h SpecializationMode):
  // CODEBRIX_CYCLES_SHADER_SPECIALIZATION=superset compiles every handler except
  // the scene-only regions the scene does not reach (the on/off identity check);
  // =0 compiles every handler (the unspecialized modules).
  specialization_mode=specialization_mode_from_environment(&superset_group);specialization_enabled=specialization_mode!=SpecializationMode::Off;
  if(const char *budget=std::getenv("CODEBRIX_CYCLES_PIPELINE_BUDGET_MS")){pipeline_budget_ms=std::strtod(budget,nullptr);tier_policy.budget_source="environment";}
  if(const char *action=std::getenv("CODEBRIX_CYCLES_PIPELINE_BUDGET_ACTION"))budget_conservative=std::strcmp(action,"conservative")==0;
  if(conservative){
    pipeline_warnings.push_back(tier_policy.reason=="opt-in"?"conservative pipeline tier requested (workgroup size 1; results may differ in the last bits but must meet the practical criterion)":
      "conservative pipeline tier selected by the "+tier_policy.reason+" ("+tier_policy.detail+"); workgroup size 1, results may differ in the last bits but must meet the practical criterion");
    pipeline_process_warning(pipeline_warnings.back());std::fprintf(stderr,"CodeBrix Cycles WebGPU warning: %s\n",pipeline_warnings.back().c_str());
  }
  run_canary();
  pipeline_process_decision(tier_policy.report_json());
}
void WebGPUDevice::select_tier(){
  AdapterIdentity identity{gpu.adapter_vendor,gpu.adapter_architecture,gpu.adapter_device,gpu.adapter_description,gpu.adapter_vendor_id,gpu.adapter_device_id};
  // Gate hook: "vendor|architecture|device|description[|vendorId|deviceId]"
  // simulates another adapter's identity for the table and record only; the
  // real adapter still compiles and renders.
  if(const char *simulated=std::getenv("CODEBRIX_CYCLES_TEST_ADAPTER")){
    std::vector<std::string> parts(1);for(const char *c=simulated;*c;c++){if(*c=='|')parts.emplace_back();else parts.back()+=*c;}
    parts.resize(std::max<size_t>(parts.size(),6));
    identity={parts[0],parts[1],parts[2],parts[3],uint32_t(std::strtoul(parts[4].c_str(),nullptr,0)),uint32_t(std::strtoul(parts[5].c_str(),nullptr,0)),true};
  }
  tier_policy.decide(identity,webgpu_runtime_version(),production_shader_hash());
  conservative=tier_policy.conservative;
  if(tier_policy.budget_ms>0)pipeline_budget_ms=tier_policy.budget_ms;
}
// Optional init canary: one representative module (the surface module with no
// optional handlers, entry prepare_surface) compiled in the full tier before
// the scene. Failure selects the conservative tier; slowness only warns.
void WebGPUDevice::run_canary(){
  if(!tier_policy.canary_enabled)return;
  if(conservative){tier_policy.canary_result("skipped",0,"conservative tier already selected");return;}
  double budget=canary_default_budget_ms;
  if(const char *value=std::getenv("CODEBRIX_CYCLES_PIPELINE_CANARY_BUDGET_MS"))budget=std::strtod(value,nullptr);
  std::string code=specialize_wgsl(surface_source(),SF_NONE);
  // Gate hook: a module the WebGPU front end rejects, as a failing compiler would.
  if(const char *test=std::getenv("CODEBRIX_CYCLES_TEST_CANARY"))if(std::strcmp(test,"fail")==0)code+="\nfn codebrix_canary_invalid( {\n";
  using clock=std::chrono::steady_clock;const auto t0=clock::now();
  auto elapsed=[&]{return std::chrono::duration<double,std::milli>(clock::now()-t0).count();};
  tier_policy.begin_pipeline("canary","prepare_surface",false);
  try{
    WGPUShaderSourceWGSL wgsl{};wgsl.chain.sType=WGPUSType_ShaderSourceWGSL;wgsl.code={code.data(),code.size()};
    WGPUShaderModuleDescriptor sd{};sd.nextInChain=&wgsl.chain;gpu.push_scope();
    cbc::Handle<WGPUShaderModule,wgpuShaderModuleRelease> shader(wgpuDeviceCreateShaderModule(gpu.get(),&sd));gpu.pop_scope();
    PipelineDiskCache::Use cached(pipeline_disk_cache,code,"prepare_surface");
    cbc::Pipeline canary=gpu.pipeline(shader,pipeline_layout,"prepare_surface","canary:prepare_surface",tier_policy.pending_descriptor(),cached.cache(),cached.file());cached.compiled();
    const double ms=elapsed();tier_policy.end_pipeline(true,ms,"");
    if(budget>0&&ms>budget){
      char text[256];std::snprintf(text,sizeof(text),"init canary took %.0f ms, over the %.0f ms canary budget; the tier is unchanged (full); first-use latency is degraded on this driver",ms,budget);
      tier_policy.canary_result("slow",ms,text);pipeline_warnings.push_back(text);pipeline_process_warning(text);std::fprintf(stderr,"CodeBrix Cycles WebGPU warning: %s\n",text);
    }else tier_policy.canary_result("passed",ms,"");
  }catch(const std::exception &e){
    const double ms=elapsed();const std::string message=e.what();
    tier_policy.end_pipeline(false,ms,message);tier_policy.canary_result("failed",ms,message);
    if(message.find("lost")!=std::string::npos)throw std::runtime_error("WebGPU init canary lost the device: "+message);
    tier_policy.switch_conservative("canary","init canary failed: "+message);conservative=true;
    pipeline_warnings.push_back("init canary failed ("+message+"); conservative pipeline tier selected before the scene compiles (workgroup size 1; results may differ in the last bits but must meet the practical criterion)");
    pipeline_process_warning(pipeline_warnings.back());std::fprintf(stderr,"CodeBrix Cycles WebGPU warning: %s\n",pipeline_warnings.back().c_str());
  }
}
WebGPUDevice::~WebGPUDevice(){try{flush();}catch(const std::exception&){}
  if(fingerprint)fingerprint->finish();}
// The fixed visit of fingerprint mode: every kernel the native scheduler can enqueue for this scene's features, once with
// one queued path and once with all of them, so that the real scheduler and the real enqueue code emit their commands.
void WebGPUDevice::fingerprint_kernel_begin(DeviceKernel kernel){
  auto &f=*fingerprint;
  if(kernel>=DEVICE_KERNEL_SHADER_EVAL_DISPLACE&&kernel<=DEVICE_KERNEL_SHADER_EVAL_VOLUME_DENSITY){f.preparing=true;f.evaluation_begin=std::chrono::steady_clock::now();}
  // A bake's paths start in INIT_FROM_BAKE (bake.cpp) where a render's start in INIT_FROM_CAMERA: the same walk follows.
  if((kernel==DEVICE_KERNEL_INTEGRATOR_INIT_FROM_CAMERA||kernel==DEVICE_KERNEL_INTEGRATOR_INIT_FROM_BAKE)&&!f.visit_ready&&f.kind==WebGPUFingerprint::Render){
    f.visit_ready=true;const uint64_t features=data.kernel_features;const int capacity=int(remaining(uintptr_t(state.path.queued_kernel))/sizeof(uint16_t));
    std::vector<DeviceKernel> kernels={DEVICE_KERNEL_INTEGRATOR_INTERSECT_CLOSEST,DEVICE_KERNEL_INTEGRATOR_SHADE_BACKGROUND,DEVICE_KERNEL_INTEGRATOR_SHADE_SURFACE};
    if(features&KERNEL_FEATURE_NODE_RAYTRACE)kernels.push_back(DEVICE_KERNEL_INTEGRATOR_SHADE_SURFACE_RAYTRACE);
    if(data.integrator.use_light_mis||data.integrator.num_lights)kernels.push_back(DEVICE_KERNEL_INTEGRATOR_SHADE_LIGHT_FORWARD);
    if((shader_features()&SF_LIGHT_NEE).any())kernels.push_back(DEVICE_KERNEL_INTEGRATOR_SHADE_LIGHT_NEE);
    kernels.insert(kernels.end(),{DEVICE_KERNEL_INTEGRATOR_INTERSECT_SHADOW,DEVICE_KERNEL_INTEGRATOR_SHADE_SHADOW});
    if(features&KERNEL_FEATURE_MNEE)kernels.push_back(DEVICE_KERNEL_INTEGRATOR_INTERSECT_MNEE);
    if(features&KERNEL_FEATURE_SUBSURFACE)kernels.push_back(DEVICE_KERNEL_INTEGRATOR_INTERSECT_SUBSURFACE);
    if(features&KERNEL_FEATURE_VOLUME)kernels.insert(kernels.end(),{DEVICE_KERNEL_INTEGRATOR_INTERSECT_VOLUME_STACK,DEVICE_KERNEL_INTEGRATOR_SHADE_VOLUME,DEVICE_KERNEL_INTEGRATOR_SHADE_VOLUME_RAY_MARCHING});
    if(features&KERNEL_FEATURE_SHADOW_LINKING)kernels.insert(kernels.end(),{DEVICE_KERNEL_INTEGRATOR_INTERSECT_DEDICATED_LIGHT,DEVICE_KERNEL_INTEGRATOR_SHADE_DEDICATED_LIGHT});
    for(DeviceKernel k:kernels)for(int work:{1,capacity})f.visit.emplace_back(int(k),work);
  }
}
void WebGPUDevice::fingerprint_kernel_end(DeviceKernel kernel){
  auto &f=*fingerprint;
  if(f.preparing){f.preparing=false;f.evaluations.push_back(std::string(device_kernel_as_string(kernel))+" "+std::to_string(std::chrono::duration<double>(std::chrono::steady_clock::now()-f.evaluation_begin).count())+" s");}
  // A kernel of the visit that this scene refuses: the message is part of the hash; the walk goes on.
  else if(f.visit_ready&&f.visit_step<=f.visit.size()&&have_error()&&kernel!=DEVICE_KERNEL_INTEGRATOR_INIT_FROM_CAMERA&&kernel!=DEVICE_KERNEL_INTEGRATOR_INIT_FROM_BAKE){f.refusals.push_back(std::string(device_kernel_as_string(kernel))+": "+error_message());error_msg.clear();}
}
// The walk's readbacks. The queue counter and the shadow path index follow the script; everything else the scheduler reads after the
// first dropped dispatch is zero, as nothing has written it: no round trip to the GPU, which other work may be holding for seconds.
bool WebGPUDevice::fingerprint_readback(uint32_t address,void *target,size_t bytes){
  auto &f=*fingerprint;
  if(f.kind!=WebGPUFingerprint::Render||!f.dry_phase)return false;
  std::memset(target,0,bytes);
  if(!f.visit_ready||f.visit_step>f.visit.size())return true;
  if(address==uint32_t(uintptr_t(state.queue_counter))&&bytes==sizeof(IntegratorQueueCounter)){
    IntegratorQueueCounter counter{};
    if(f.visit_step<f.visit.size())counter.num_queued[f.visit[f.visit_step].first]=f.visit[f.visit_step].second;
    f.visit_step++;std::memcpy(target,&counter,bytes);
  }else if(address==uint32_t(uintptr_t(state.next_shadow_path_index))&&bytes==sizeof(int)){const int used=128;std::memcpy(target,&used,bytes);}
  return true;
}
WGPUCommandEncoder WebGPUDevice::commands(){if(!encoder.value)encoder=decltype(encoder)(wgpuDeviceCreateCommandEncoder(gpu.get(),nullptr));return encoder;}
void WebGPUDevice::flush(){if(!encoder.value)return;
  gpu.push_scope();cbc::Handle<WGPUCommandBuffer,wgpuCommandBufferRelease> command(wgpuCommandEncoderFinish(encoder,nullptr));gpu.pop_scope();
  wgpuQueueSubmit(gpu.get_queue(),1,&command.value);encoder={};submissions++;gpu.check();
}
// Waits for everything submitted. A failed device keeps its error, and an encoder it still holds, for recover().
void WebGPUDevice::finish(){
  if(!have_error())try{flush();}catch(const std::exception&){}
  // A render that ended well has already waited for its last read-back; a hung GPU must not keep a failed one for long.
  for(int second=0;second<10;second++){WGPUCodebrixPollResult result{};
    if(wgpuCodebrixDevicePoll(gpu.get(),true,1000000000,nullptr,&result)==WGPUStatus_Success||result!=WGPUCodebrixPollResult_Timeout)return;}
}
uint32_t WebGPUDevice::allocate(size_t bytes){
  require(bytes>0,"Empty device allocation");const size_t extent=aligned(bytes);
  for(;;){
    for(auto it=free_ranges.begin();it!=free_ranges.end();++it)if(it->second>=extent){
      uint32_t address=it->first;size_t tail=it->second-extent;free_ranges.erase(it);
      if(tail)free_ranges.emplace(address+extent,tail);
      allocations.emplace(address,Allocation{bytes,extent});return address;
    }
    const size_t limit=std::min<uint64_t>(gpu.limits.maxBufferSize,gpu.limits.maxStorageBufferBindingSize)&~size_t(15);
    if(extent>limit-16||arena_bytes>=limit){
      size_t used=0;for(const auto &[address,allocation]:allocations)used+=allocation.extent;
      throw std::runtime_error(std::string(extent>limit-16?"WebGPU allocation exceeds storage binding limit":"WebGPU device arena exhausted (storage binding limit)")+
        " ("+std::to_string(limit)+" bytes; arena "+std::to_string(arena_bytes)+" bytes, "+std::to_string(used)+" bytes in "+
        std::to_string(allocations.size())+" allocations; request "+std::to_string(bytes)+" bytes)");
    }
    size_t next=std::min(limit,std::max({size_t(65536),arena_bytes*2,arena_bytes+extent+16}));
    require(next>arena_bytes,"WebGPU device arena cannot grow");flush();
    auto replacement=gpu.buffer(next,WGPUBufferUsage_Storage|WGPUBufferUsage_CopySrc|WGPUBufferUsage_CopyDst);
    if(arena.value){wgpuCommandEncoderCopyBufferToBuffer(commands(),arena,0,replacement,0,arena_bytes);flush();}
    const uint32_t old=arena_bytes?uint32_t(arena_bytes):16;size_t added=next-old;
    auto last=free_ranges.empty()?free_ranges.end():std::prev(free_ranges.end());
    if(last!=free_ranges.end()&&last->first+last->second==old)last->second+=added;
    else free_ranges.emplace(old,added);
    arena=std::move(replacement);arena_bytes=next;growths++;
  }
}
void WebGPUDevice::release(uint32_t address){
  auto it=allocations.find(address);require(it!=allocations.end(),"Free of unknown WebGPU pointer");
  auto [free_it,inserted]=free_ranges.emplace(address,it->second.extent);require(inserted,"Duplicate WebGPU free");allocations.erase(it);
  if(free_it!=free_ranges.begin()){auto previous=std::prev(free_it);if(previous->first+previous->second==free_it->first){previous->second+=free_it->second;free_ranges.erase(free_it);free_it=previous;}}
  auto next=std::next(free_it);if(next!=free_ranges.end()&&free_it->first+free_it->second==next->first){free_it->second+=next->second;free_ranges.erase(next);}
}
size_t WebGPUDevice::remaining(uint64_t address)const{
  require(address&&address<=UINT32_MAX,"Invalid WebGPU virtual pointer");auto it=allocations.upper_bound(uint32_t(address));
  require(it!=allocations.begin(),"Unknown WebGPU virtual pointer");--it;
  require(address-it->first<it->second.bytes,"WebGPU pointer outside allocation");return it->second.bytes-(address-it->first);
}
void WebGPUDevice::validate(uint64_t address,size_t bytes)const{require(bytes<=remaining(address),"WebGPU range outside allocation");}
void WebGPUDevice::upload(uint32_t address,const void *source,size_t bytes){
  if(!bytes)return;
  validate(address,bytes);require(address%4==0&&source,"Unaligned/null WebGPU upload");flush();
  std::vector<uint32_t> padded((bytes+3)/4);std::memcpy(padded.data(),source,bytes);
  wgpuQueueWriteBuffer(gpu.get_queue(),arena,address,padded.data(),padded.size()*4);uploads++;gpu.check();
  if(fingerprint)fingerprint->upload(address,padded.data(),padded.size()*4);
  if(observer)observer->upload(address,padded.data(),padded.size()*4);
}
void WebGPUDevice::download(uint32_t address,void *target,size_t bytes){
  if(!bytes)return;
  validate(address,bytes);require(target,"Null WebGPU download");
  if(fingerprint&&fingerprint_readback(address,target,bytes))return;
  const uint32_t begin=address&~3u;size_t length=(address-begin+bytes+3)&~size_t(3);
  auto staging=gpu.buffer(length,WGPUBufferUsage_CopyDst|WGPUBufferUsage_MapRead);
  wgpuCommandEncoderCopyBufferToBuffer(commands(),arena,begin,staging,0,length);flush();
  std::vector<uint8_t> result(length);gpu.read(staging,result.data(),length);std::memcpy(target,result.data()+address-begin,bytes);downloads++;
  if(observer)observer->readback(address,target,bytes);
}
void WebGPUDevice::zero(uint32_t address,size_t bytes){if(!bytes)return;validate(address,bytes);require(address%4==0,"Unaligned WebGPU clear");wgpuCommandEncoderClearBuffer(commands(),arena,address,(bytes+3)&~size_t(3));if(observer)observer->clear(address,(bytes+3)&~size_t(3));if(fingerprint)fingerprint->clear(address,(bytes+3)&~size_t(3));}
void WebGPUDevice::sync(){
  uint32_t error=0;download(error_word,&error,4);
  if(error){
    std::string message="WebGPU scheduler kernel reported invalid data (mask "+std::to_string(error)+"):";
    for(auto [bit,label]:{std::pair{1u," invalid state/data"},std::pair{2u," unsupported SVM opcode or scene-specialized handler"},
        std::pair{4u," SVM bytecode outside table"},std::pair{8u," invalid/uninitialized SVM stack"},
        std::pair{16u," an SVM node parameter without a defined result (for example a number that is not finite, or too large, converted to an integer)"},std::pair{32u," SVM instruction limit"},std::pair{64u," invalid attribute map/data"},
        std::pair{128u," invalid image descriptor/data"},std::pair{256u," tiled image in a module without the tile cache regions"},
        // 65536: a bake texel on a zero-area triangle in a module built without BAKE_ZERO_AREA, which the scan of the bake
        // target's triangles (pipelines.cpp bake_zero_area) rules out: an internal inconsistency, not a refusal.
        std::pair{512u," lookup table read outside its table"},
        std::pair{65536u," bake texel on a zero-area triangle that the scan of the bake target did not find"},
        // A light sample with a NaN direction at a closure whose value is NaN there, with a light pass that the pinned kernel
        // then fills with a NaN (wavefront_lighting.wgsl surface_direct_light; native/DEVICE.md, item 148).
        std::pair{131072u," WebGPU degenerate area light with a spread of zero not implemented"},
        std::pair{262144u," WebGPU degenerate background light portal not implemented"}})
      if(error&bit)message+=label;
    throw std::runtime_error(message);
  }
}
void WebGPUDevice::mem_alloc(device_memory &mem){guard([&]{if(mem.type==MEM_IMAGE_TEXTURE){auto &image=static_cast<device_image&>(mem);
    require(image.info.data_type<=IMAGE_DATA_TYPE_USHORT,"WebGPU sparse image formats not implemented");
    require(image.info.width>0&&image.info.height>0&&image.info.width<=INT32_MAX/2&&image.info.height<=INT32_MAX/2,"Invalid resident image dimensions");
    require(image.info.interpolation<INTERPOLATION_NUM_TYPES&&image.info.extension<EXTENSION_NUM_TYPES,"Invalid image sampling mode");
    const size_t pixel_bytes[]={16,4,8,4,1,2,8,2};
    require(uint64_t(image.info.width)*image.info.height*pixel_bytes[image.info.data_type]==mem.memory_size(),"Image storage size mismatch");
    require(image.image_info_id<gpu.limits.maxStorageBufferBindingSize/(sizeof(KernelImageInfo)+8),"Image descriptor index exceeds device limit");
    auto it=images.find(image.image_info_id);require(it==images.end()||it->second==&image,"Duplicate image descriptor ownership");
  }
  if(!mem.device_pointer&&mem.memory_size()){mem.device_pointer=allocate(mem.memory_size());mem.device_size=mem.memory_size();stats.mem_alloc(mem.device_size);
    // What no kernel writes (image.cpp tile_transaction): scene tables except the tile access state, read-only inputs, images.
    if(mem.type==MEM_READ_ONLY||mem.type==MEM_IMAGE_TEXTURE||(mem.type==MEM_GLOBAL&&std::strcmp(mem.global_name(),"image_texture_tile_access_state")!=0))
      tile_readonly.insert(uint32_t(mem.device_pointer));}});}
void WebGPUDevice::mem_copy_to(device_memory &mem){guard([&]{mem_alloc(mem);require(!have_error(),"WebGPU allocation failed");
  if(fingerprint){fingerprint->label=mem.log_name();
    // KernelImageTexture is built on the stack and copied whole: the 8 bytes before transform_3d are whatever was on the stack (a pointer on Android).
    if(mem.type==MEM_GLOBAL&&std::strcmp(mem.global_name(),"image_textures")==0){fingerprint->mask_stride=sizeof(KernelImageTexture);fingerprint->mask_begin=offsetof(KernelImageTexture,use_transform_3d)+sizeof(uint);fingerprint->mask_end=offsetof(KernelImageTexture,transform_3d);}}
  // The Raycast records' padding byte, a stack copy of the scene compiler, cleared before the upload (native/DEVICE.md 55).
  if(mem.type==MEM_GLOBAL&&std::strcmp(mem.global_name(),"svm_nodes")==0&&mem.memory_size()&&mem.memory_size()%4==0){
    std::vector<uint32_t> words(mem.memory_size()/4);std::memcpy(words.data(),mem.host_pointer,mem.memory_size());
    svm_canonical_padding(words);std::memcpy(mem.host_pointer,words.data(),mem.memory_size());}
  if(mem.memory_size())upload(uint32_t(mem.device_pointer),mem.host_pointer,mem.memory_size());
  if(mem.type==MEM_GLOBAL){globals[mem.global_name()]=uint32_t(mem.device_pointer);
    auto copy=[&](auto &records){using T=typename std::remove_reference_t<decltype(records)>::value_type;
      require(mem.memory_size()%sizeof(T)==0,"Invalid native lighting table size");records.resize(mem.memory_size()/sizeof(T));
      if(mem.memory_size())std::memcpy(static_cast<void*>(records.data()),mem.host_pointer,mem.memory_size());};
    if(std::strcmp(mem.global_name(),"lights")==0){copy(light_records);
      // An area light whose axis length underflows (normalize_len of a vector whose squared length is zero) holds NaNs and
      // infinities in that axis, one whose length overflows a zero axis of infinite length. The device's copy holds a zero
      // axis of zero length in both cases, +0 for the NaN axis and -0 for the overflowed one (native/DEVICE.md, items 148
      // and 233; the WGSL regions LIGHT_AREA_DEGENERATE give the CPU's comparisons with the NaN axis, LIGHT_AREA_OVERFLOW
      // the arithmetic with the infinite length). An axis of infinities without a NaN is left as it is and refused
      // (lighting.cpp).
      bool degenerate=false;light_axis_overflow.assign(light_records.size(),0);
      for(KernelLight &light:light_records)if(light.type==LIGHT_AREA)
        for(auto [axis,len]:{std::pair{&light.area.axis_u,&light.area.len_u},std::pair{&light.area.axis_v,&light.area.len_v}}){
          const bool nan=std::isnan(axis->x)||std::isnan(axis->y)||std::isnan(axis->z);
          if(std::isinf(*len))light_axis_overflow[size_t(&light-light_records.data())]|=uint8_t(axis==&light.area.axis_u?1:2);
          // The overflowed axis keeps a length of -0, which the LIGHT_AREA_OVERFLOW regions read (item 233). This file is
          // compiled without signed zeros, so the marker is written as its bits and read from light_axis_overflow.
          if((*len==0&&nan)||std::isinf(*len)){const uint32_t bits=std::isinf(*len)?0x80000000u:0u;*axis=zero_float3();std::memcpy(len,&bits,sizeof(bits));degenerate=true;}}
      if(degenerate)upload(uint32_t(mem.device_pointer),light_records.data(),mem.memory_size());}
    if(std::strcmp(mem.global_name(),"light_distribution")==0)copy(light_distribution_records);
    if(std::strcmp(mem.global_name(),"light_tree_nodes")==0)copy(light_tree_nodes);
    if(std::strcmp(mem.global_name(),"light_tree_emitters")==0)copy(light_tree_emitters);
    if(std::strcmp(mem.global_name(),"shaders")==0)copy(shader_records);
    if(std::strcmp(mem.global_name(),"objects")==0)copy(object_records);
    if(std::strcmp(mem.global_name(),"bvh_nodes")==0){copy(bvh_node_words);svm_generation++;}
    if(std::strcmp(mem.global_name(),"object_flag")==0){copy(object_flag_records);object_flag_memory=&mem;}
    if(std::strcmp(mem.global_name(),"tri_vindex")==0){tri_vindex_memory=&mem;svm_generation++;}
    if(std::strcmp(mem.global_name(),"tri_verts")==0){tri_verts_memory=&mem;svm_generation++;}
    if(std::strcmp(mem.global_name(),"curves")==0){copy(curve_records);svm_generation++;}
    if(std::strcmp(mem.global_name(),"points_shader")==0){copy(point_shader_words);svm_generation++;}
    if(std::strcmp(mem.global_name(),"tri_shader")==0){smooth_triangles=false;
      for(size_t i=0;i<mem.memory_size()/sizeof(uint);i++)smooth_triangles|=(static_cast<const uint*>(mem.host_pointer)[i]&SHADER_SMOOTH_NORMAL)!=0;}
    // Exact SVM program copy: selects the WGSL handlers this scene can reach.
    if(std::strcmp(mem.global_name(),"svm_nodes")==0)copy(svm_node_words);
    if(std::strcmp(mem.global_name(),"tri_shader")==0){copy(tri_shader_words);svm_generation++;}
    if(std::strcmp(mem.global_name(),"prim_index")==0){copy(prim_index_words);mnee_generation++;}
    if(std::strcmp(mem.global_name(),"prim_object")==0){copy(prim_object_words);mnee_generation++;}
    // Tile descriptors of tiled images: the scene's modules take the TILED_IMAGES regions (pipelines.cpp shader_features).
    if(std::strcmp(mem.global_name(),"image_texture_tile_descriptors")==0&&tiled_images!=(mem.memory_size()!=0)){tiled_images=mem.memory_size()!=0;svm_generation++;}
    if(std::strcmp(mem.global_name(),"svm_nodes")==0||std::strcmp(mem.global_name(),"shaders")==0||std::strcmp(mem.global_name(),"lights")==0||std::strcmp(mem.global_name(),"light_distribution")==0||std::strcmp(mem.global_name(),"light_tree_emitters")==0||std::strcmp(mem.global_name(),"object_flag")==0)svm_generation++;
  }
  if(mem.type==MEM_IMAGE_TEXTURE){auto &image=static_cast<device_image&>(mem);images[image.image_info_id]=&image;
    globals["image_pixels_"+std::to_string(image.image_info_id)]=uint32_t(mem.device_pointer);image_info_dirty=true;}});}
void WebGPUDevice::mem_copy_from(device_memory &mem,size_t y,size_t w,size_t h,size_t elem){guard([&]{
  require(w==0||elem<=SIZE_MAX/w,"Readback size overflow");size_t row=w*elem;
  require(!row||(y<=SIZE_MAX/row&&h<=SIZE_MAX/row),"Readback range overflow");size_t offset=y*row,bytes=h*row;
  require(offset<=mem.memory_size()&&bytes<=mem.memory_size()-offset&&mem.host_pointer,"Invalid Cycles readback range");
  if(bytes)download(mem.device_pointer+offset,static_cast<char*>(mem.host_pointer)+offset,bytes);});}
void WebGPUDevice::mem_zero(device_memory &mem){guard([&]{mem_alloc(mem);require(!have_error(),"WebGPU allocation failed");if(mem.memory_size())zero(uint32_t(mem.device_pointer),mem.memory_size());});}
void WebGPUDevice::mem_free(device_memory &mem){std::lock_guard lock(mutex);try{
  if(mem.device_pointer){flush();release(uint32_t(mem.device_pointer));stats.mem_free(mem.device_size);tile_readonly.erase(uint32_t(mem.device_pointer));
    if(mem.type==MEM_GLOBAL){globals.erase(mem.global_name());
      if(std::strcmp(mem.global_name(),"lights")==0)light_records.clear();
      if(std::strcmp(mem.global_name(),"light_distribution")==0)light_distribution_records.clear();
      if(std::strcmp(mem.global_name(),"light_tree_nodes")==0)light_tree_nodes.clear();
      if(std::strcmp(mem.global_name(),"light_tree_emitters")==0)light_tree_emitters.clear();
      if(std::strcmp(mem.global_name(),"shaders")==0)shader_records.clear();
      if(std::strcmp(mem.global_name(),"objects")==0)object_records.clear();
      if(std::strcmp(mem.global_name(),"bvh_nodes")==0){bvh_node_words.clear();svm_generation++;}
      if(std::strcmp(mem.global_name(),"object_flag")==0){object_flag_records.clear();object_flag_memory=nullptr;}
      if(std::strcmp(mem.global_name(),"tri_vindex")==0)tri_vindex_memory=nullptr;
      if(std::strcmp(mem.global_name(),"tri_verts")==0)tri_verts_memory=nullptr;
      if(std::strcmp(mem.global_name(),"curves")==0){curve_records.clear();svm_generation++;}
      if(std::strcmp(mem.global_name(),"points_shader")==0){point_shader_words.clear();svm_generation++;}
      if(std::strcmp(mem.global_name(),"tri_shader")==0)smooth_triangles=false;
      if(std::strcmp(mem.global_name(),"svm_nodes")==0)svm_node_words.clear();
      if(std::strcmp(mem.global_name(),"tri_shader")==0){tri_shader_words.clear();svm_generation++;}
      if(std::strcmp(mem.global_name(),"prim_index")==0){prim_index_words.clear();mnee_generation++;}
      if(std::strcmp(mem.global_name(),"prim_object")==0){prim_object_words.clear();mnee_generation++;}
      if(std::strcmp(mem.global_name(),"image_texture_tile_descriptors")==0&&tiled_images){tiled_images=false;svm_generation++;}
      if(std::strcmp(mem.global_name(),"svm_nodes")==0||std::strcmp(mem.global_name(),"shaders")==0||std::strcmp(mem.global_name(),"lights")==0||std::strcmp(mem.global_name(),"light_distribution")==0||std::strcmp(mem.global_name(),"light_tree_emitters")==0||std::strcmp(mem.global_name(),"object_flag")==0)svm_generation++;}
    if(mem.type==MEM_IMAGE_TEXTURE){auto &image=static_cast<device_image&>(mem);images.erase(image.image_info_id);
      globals.erase("image_pixels_"+std::to_string(image.image_info_id));image_info_dirty=true;}
    mem.device_pointer=0;mem.device_size=0;}
  }catch(const std::exception &e){set_error(e.what());}}
void WebGPUDevice::mem_move_to_host(device_memory&){set_error("WebGPU host-memory fallback not implemented");}
void WebGPUDevice::const_copy_to(const char *name,void *host,size_t size){guard([&]{
  const void *bytes=host;KernelData uploaded;
  if(std::strcmp(name,"data")==0){require(size==sizeof(data),"KernelData layout mismatch");data=*static_cast<KernelData*>(host);svm_generation++;
    // A negative transparent_max_bounce reads as 0 in every kernel comparison (path_state.h path_state_next, shade_light.h,
    // intersect_dedicated_light.h: a count of at least 1 against it; intersect_shadow.h: max(limit - count, 0)); the WGSL
    // compares unsigned, so the device's copy holds 0 (native/DEVICE.md, item 289).
    if(data.integrator.transparent_max_bounce<0){uploaded=data;uploaded.integrator.transparent_max_bounce=0;bytes=&uploaded;}}
  else if(std::strcmp(name,"integrator_state")==0){require(size==sizeof(state),"IntegratorStateGPU layout mismatch");update_state(*static_cast<IntegratorStateGPU*>(host));}
  else throw std::runtime_error("Unsupported WebGPU constant: "+std::string(name));
  auto &address=constants[name];if(address&&remaining(address)!=size){release(address);address=0;}
  if(!address)address=allocate(size);
  upload(address,bytes,size);
});}
// Recorder entries 27-33: the INTERSECT_MNEE entries in dispatch order (35 = shade_surface_sample, 36 =
// shade_surface_passes, 37 = cryptomatte_postprocess, 38 = connect_surface_ao, 42 = shade_surface_light_background,
// 43-44 = volume_guiding_filter_x/_y, 45-46 = shade_volume_segment, shade_volume_light, 47 = intersect_subsurface,
// 48 = shade_volume_phase, 49 = shade_volume_heterogeneous, 50 = shade_volume_ray_marching, 51 = shade_volume_tree_select, 52 = shade_volume_light_triangle,
// 53-56 = intersect_dedicated_light, shade_dedicated_light_lamp, dedicated_light_tree_pdf, shade_dedicated_light, 57 = mnee_select,
// 58 = intersect_shadow_all, 59-60 = shade_surface_huang_eval, shade_surface_huang_sample, 61 = intersect_subsurface_disk,
// 62 = shade_volume_light_background, 63 = intersect_subsurface_volume_stack, 64 = intersect_subsurface_motion, 65-66 = mnee_light_sample, mnee_light_update), 67 = shade_volume_heterogeneous_eval,
// 68 = mnee_project, 69-73 = the staged shader evaluation of the surface stage (69 prepare_surface as the nodes stage, 70-71 prepare_surface_heavy,
// prepare_surface_closure, 72-73 prepare_surface_raytrace_heavy, prepare_surface_raytrace_closure; 26 stays the raytrace queue's nodes stage).
static unsigned mnee_entry_of(const WebGPUDevice &d,WGPUComputePipeline actual){
  for(unsigned i=0;i<WebGPUDevice::mnee_entries;i++)if(d.mnee_pipelines[i].value&&actual==d.mnee_pipelines[i].value)return 27+i;
  return ~0u;}
void WebGPUDevice::dispatch(const std::array<uint32_t,32> &params,uint32_t work,WGPUComputePipeline pipeline,uint32_t workgroup_size){
  require(workgroup_size>0&&workgroup_size<=gpu.limits.maxComputeWorkgroupSizeX&&
          workgroup_size<=gpu.limits.maxComputeInvocationsPerWorkgroup,"Invalid workgroup size");
  const uint64_t groups=(uint64_t(work)+workgroup_size-1)/workgroup_size;
  require(work>0&&groups<=gpu.limits.maxComputeWorkgroupsPerDimension,"Dispatch exceeds device limits");
  if(fingerprint&&!fingerprint->dispatch(pipeline?pipeline:controls.value,params,work,workgroup_size,!pipeline||pipeline==controls.value))return;
  if(observer){
    const WGPUComputePipeline actual=pipeline?pipeline:controls.value;
    unsigned entry=actual==controls.value?0:actual==camera.value?1:actual==closest.value?2:actual==background.value?3:actual==surface.value?4:actual==surface_prepare.value?(surface_prepare_rounds?69u:5u):actual==shadow_intersect.value?6:actual==shadow_shade.value?7:actual==light_forward.value?8:actual==surface_geometry.value?9:actual==volume_stack.value?10:actual==volume.value?11:actual==shadow_transparent.value?12:actual==surface_light.value?13:actual==volume_density.value?14:actual==surface_connect.value?15:actual==shadow_shader_data.value?16:actual==surface_light_triangle.value?17:actual==light_nee.value?18:actual==background_eval.value?19:actual==light_nee_prepare.value?20:actual==surface_light_select.value?21:actual==light_tree_forward.value?22:actual==sc_assign.value?23:actual==sc_split.value?24:actual==sc_count.value?25:actual==surface_prepare_raytrace.value?26:actual==mnee_cleanup.value?34:actual==surface_sample.value?35:actual==surface_passes.value?36:actual==film_post.value?37:actual==surface_ao.value?38:actual==film_adaptive_check.value?39:actual==film_adaptive_x.value?40:actual==film_adaptive_y.value?41:actual==surface_light_background.value?42:actual==film_volume_x.value?43:actual==film_volume_y.value?44:actual==volume_segment.value?45:actual==volume_light.value?46:actual==subsurface_walk.value?47:actual==volume_phase.value?48:actual==volume_heterogeneous.value?49:actual==volume_ray_marching.value?50:actual==volume_tree_select.value?51:actual==volume_light_triangle.value?52:actual==dedicated_intersect.value?53:actual==dedicated_lamp.value?54:actual==dedicated_tree.value?55:actual==dedicated_shade.value?56:actual==mnee_select.value?57:actual==shadow_intersect_all.value?58:actual==surface_huang_eval.value?59:actual==surface_huang_sample.value?60:actual==subsurface_disk.value?61:actual==volume_light_background.value?62:actual==subsurface_volume_stack.value?63:actual==subsurface_motion.value?64:actual==mnee_light_sample.value?65:actual==mnee_light_update.value?66:actual==volume_heterogeneous_eval.value?67:actual==mnee_project.value?68:actual==surface_prepare_heavy.value?70:actual==surface_prepare_closure.value?71:actual==surface_prepare_raytrace_heavy.value?72:actual==surface_prepare_raytrace_closure.value?73:mnee_entry_of(*this,actual);
    require(entry<74,"Recorder encountered an unknown pipeline");observer->dispatch(params,work,entry,workgroup_size);
  }
  auto uniform=gpu.buffer(sizeof(params),WGPUBufferUsage_Uniform|WGPUBufferUsage_CopyDst,params.data());
  std::array<WGPUBindGroupEntry,2> entries{};entries[0].binding=0;entries[0].buffer=arena;entries[0].size=arena_bytes;
  entries[1].binding=1;entries[1].buffer=uniform;entries[1].size=sizeof(params);
  WGPUBindGroupDescriptor bd{};bd.layout=bind_layout;bd.entryCount=2;bd.entries=entries.data();gpu.push_scope();
  cbc::BindGroup group(wgpuDeviceCreateBindGroup(gpu.get(),&bd));gpu.pop_scope();
  cbc::Handle<WGPUComputePassEncoder,wgpuComputePassEncoderRelease> pass(wgpuCommandEncoderBeginComputePass(commands(),nullptr));
  wgpuComputePassEncoderSetPipeline(pass,pipeline?pipeline:controls.value);wgpuComputePassEncoderSetBindGroup(pass,0,group,0,nullptr);
  wgpuComputePassEncoderDispatchWorkgroups(pass,uint32_t(groups),1,1);wgpuComputePassEncoderEnd(pass);dispatches++;
}
bool WebGPUDevice::recover(std::string &reason){
  std::lock_guard lock(mutex);
  if(!have_error())return true;
  try{gpu.check();}catch(const std::exception &e){reason=e.what();return false;}
  // Drop commands encoded before the failure and clear the kernel error word,
  // so the next render starts from a clean command stream and status.
  try{encoder={};zero(error_word,4);flush();gpu.check();}catch(const std::exception &e){reason=e.what();return false;}
  error_msg.clear();return true;
}
// Host C API seams (native/host/cycles_host.cpp).
bool webgpu_recover(Device *device,std::string &reason){
  auto *webgpu=dynamic_cast<WebGPUDevice*>(device);if(!webgpu){reason="not a WebGPU device";return false;}
  return webgpu->recover(reason);
}
void host_pipeline_cache_config(bool off,const char *directory){
  PipelineCacheConfig config;config.off=off;config.directory=directory?directory:"";set_pipeline_cache_config(config);
}
void host_pipeline_cache_allow_default(){allow_default_pipeline_cache();}
void host_tier_config(uint32_t tier,bool record_off,bool read_only,bool canary,const char *directory){
  DeviceTierConfig config;config.request=tier;config.record_off=record_off;config.record_read_only=read_only;config.canary=canary;
  config.record_directory=directory?directory:"";set_device_tier_config(config);
}
// The lock of native/src/gpu_lock.h: which GPU a device is on, and the end of everything submitted to it.
bool webgpu_gpu_identity(Device *device,std::string &address,uint32_t &vendor,uint32_t &id){
  auto *webgpu=dynamic_cast<WebGPUDevice*>(device);if(!webgpu)return false;
  address=webgpu->gpu.gpu.address;vendor=webgpu->gpu.adapter_vendor_id;id=webgpu->gpu.adapter_device_id;return true;
}
void webgpu_finish(Device *device){
  auto *webgpu=dynamic_cast<WebGPUDevice*>(device);if(!webgpu)return;
  std::lock_guard lock(webgpu->mutex);webgpu->finish();
}
std::string webgpu_device_report_json(Device *device){
  auto *webgpu=dynamic_cast<WebGPUDevice*>(device);if(!webgpu)return {};
  std::lock_guard lock(webgpu->mutex);return webgpu->pipeline_report_json();
}
std::string webgpu_pipeline_cache_report_json(Device *device){
  auto *webgpu=dynamic_cast<WebGPUDevice*>(device);if(!webgpu)return {};
  std::lock_guard lock(webgpu->mutex);return webgpu->pipeline_disk_cache.report_json();
}
std::string webgpu_adapter_report_json(Device *device){
  auto *webgpu=dynamic_cast<WebGPUDevice*>(device);if(!webgpu)return {};
  std::lock_guard lock(webgpu->mutex);return webgpu->adapter_report_json();
}
unique_ptr<Device> device_webgpu_create(const DeviceInfo &i,Stats &s,Profiler &p,bool h){
  try{return make_unique<WebGPUDevice>(i,s,p,h);}catch(const std::exception &e){auto bad=i;bad.type=DEVICE_DUMMY;bad.error_msg=e.what();return device_dummy_create(bad,s,p,h);}}
// Why the last device enumeration found no WebGPU device (empty when it found one), so that
// cbc_host_create can report the cause instead of only "Requested device is unavailable".
static std::mutex unavailable_mutex;static std::string unavailable_reason;
std::string webgpu_unavailable_reason(){std::lock_guard lock(unavailable_mutex);return unavailable_reason;}
// The GPU cbc_host_create_on_gpus names for the host it is creating on this thread; empty: the automatic choice.
static thread_local std::string requested_gpu;
void host_gpu_request(const char *address){requested_gpu=address?address:"";}
std::string webgpu_gpus_json(){return cbc::Device::list_gpus_json();}
void device_webgpu_info(vector<DeviceInfo> &devices){try{
  cbc::Device gpu(false,requested_gpu);DeviceInfo info;info.type=DEVICE_WEBGPU;info.id="WEBGPU_"+gpu.adapter_name;info.description=gpu.adapter_name;
  if(!gpu.gpu.address.empty())info.id+=gpu_address_mark+gpu.gpu.address;
  info.has_gpu_queue=true;info.has_mnee_=true;info.has_execution_optimization=false;devices.push_back(info);
  std::lock_guard lock(unavailable_mutex);unavailable_reason.clear();
}catch(const std::exception &e){std::lock_guard lock(unavailable_mutex);unavailable_reason=e.what();} }
}
