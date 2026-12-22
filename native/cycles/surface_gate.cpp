// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
#include "wavefront_test.h"
#include "wavefront.h"
#include "surface_reference.h"
#include "scene/scene.h"
#include "scene/mesh.h"
#include "scene/object.h"
#include "scene/camera.h"
#include "scene/integrator.h"
#include "scene/shader_graph.h"
#include "scene/shader_nodes.h"
#include "util/progress.h"
#include "util/task.h"
#include <algorithm>
#include <bit>
#include <cfloat>
#include <cmath>
#include <fstream>
#include <iostream>
#include <iomanip>
#include <set>
using namespace ccl;
using namespace wavefront_test;
// Diagnostic (CODEBRIX_GATE_ALL_MISMATCHES=1): every practical or integer mismatch is
// reported and the gate fails at the end instead of at the first one; the criterion and
// the verdict are unchanged.
static unsigned long gate_mismatches=0;
static void gate_require(bool ok,const std::string &message){
  if(ok)return;
  static const bool all=std::getenv("CODEBRIX_GATE_ALL_MISMATCHES")!=nullptr;
  if(!all)wavefront_test::require(false,message);
  gate_mismatches++;std::cerr<<"MISMATCH "<<message<<'\n';}
// One evaluation's mismatches, collected before they are judged: path >= 0 is a state field of that path,
// kind 1 the film, kind 2 the queue counters.
struct Miss {int path;int kind;bool queued_kernel;std::string message;};
#if defined(CBC_BSDF_FIXTURE)
// Velvet subnormal rule (the maintainer's ruling, native/DEVICE.md open item 29). A path-state difference is accepted only when
// (a) every differing path's evaluated closures contain an Ashikhmin velvet closure (the original CPU surface shader on
// the input state), (b) the queue counters differ only together with a differing velvet path's next kernel, (c) the
// film written by the stage matches the normal CPU oracle by the practical criterion (no film difference is accepted),
// and (d) the whole evaluation (state, film and counters) matches, by the same criterion, the original CPU oracle run
// with flush-to-zero and denormals-are-zero (original_surface_flush_to_zero). Any other difference fails the gate.
struct VelvetRule {unsigned evaluations=0;uint64_t mismatches=0,paths=0,ftz_checks=0;std::vector<std::string> lines;};
static VelvetRule velvet_rule;
#endif
#include "surface_fixture.h"
struct Metrics {uint64_t paths=0,integers=0,floats=0,strict=0;unsigned cases=0;double maximum=0,maximum_bound_ratio=0;float maximum_actual=0,maximum_expected=0;std::string maximum_field;};
static void configure(KernelData &data){
  data.background.use_mis=0;data.integrator.num_lights=0;data.integrator.use_light_mis=0;data.integrator.use_direct_light=0;data.integrator.use_caustics=0;
  data.integrator.filter_glossy=FLT_MAX;data.max_closures=MAX_CLOSURE;data.kernel_features|=KERNEL_FEATURE_LIGHT_PASSES;
  auto &f=data.film;f.pass_stride=48;f.pass_combined=0;f.pass_emission=4;f.pass_adaptive_aux_buffer=7;
  f.pass_diffuse_direct=11;f.pass_glossy_direct=14;f.pass_transmission_direct=17;
  f.pass_diffuse_indirect=20;f.pass_glossy_indirect=23;f.pass_transmission_indirect=26;
  f.pass_lightgroup=29;f.pass_flag=0;f.light_pass_flag=PASSMASK(COMBINED)|PASSMASK(EMISSION);
}
static std::vector<int> initialize_paths(Scene &scene,std::vector<IntegratorStateCPU> &states){
  auto ids=states_for(scene,states);
  for(int i:ids){auto &s=states[i];s.path.render_pixel_index=i%193;s.path.throughput=make_float3(.6,.8,.4);s.path.continuation_probability=1;
    s.path.flag=PATH_RAY_MIS_SKIP|PATH_RAY_TRANSPARENT_BACKGROUND;s.path.min_ray_pdf=FLT_MAX;s.ray.tmax=FLT_MAX;
    s.path.pass_diffuse_weight=make_float3(.2,.3,.4);s.path.pass_glossy_weight=make_float3(.4,.3,.2);
#if defined(CBC_PRINCIPLED_FIXTURE) && CBC_PRINCIPLED_FIXTURE>=2
    // The dispersion fixtures: every fourth path is monochromatic already (update_path_throughput_for_dispersion leaves it).
    if((i/3)%4==3)s.path.flag|=PATH_RAY_SPECTRAL;
#endif
    }
  return ids;
}
static void evaluate(WebGPUDevice &d,Scene &scene,const std::vector<Field>&layout,
    const std::vector<IntegratorStateCPU>&input,const std::vector<int>&ids,const std::string &label,Metrics &m,bool dense=false){
  const size_t count=193*scene.dscene.data.film.pass_stride;std::vector<float> wanted(count,.125f);auto expected=input;
  original_surface(scene.dscene,ids,expected,wanted);upload(d,layout,input);
  device_vector<float> film(&d,"surface_film",MEM_READ_WRITE);film.alloc(count);std::fill_n(film.data(),count,.125f);film.copy_to_device();
  device_vector<int> selected(&d,"surface_indices",MEM_READ_WRITE);selected.alloc(std::max<size_t>(1,ids.size()));std::copy(ids.begin(),ids.end(),selected.data());selected.copy_to_device();
  IntegratorQueueCounter counter{};counter.num_queued[DEVICE_KERNEL_INTEGRATOR_SHADE_SURFACE]=ids.size();d.upload(uintptr_t(d.state.queue_counter),&counter,sizeof(counter));
  auto queue=d.gpu_queue_create();int n=ids.size();device_ptr selection=dense?0:selected.device_pointer;
  DeviceKernelArguments args;args.add(&selection);args.add(&film.device_pointer);args.add(&n);
  require(queue->enqueue(DEVICE_KERNEL_INTEGRATOR_SHADE_SURFACE,n? n+63:0,args),label+": "+d.error_message());require(queue->synchronize(),label+": "+d.error_message());
  auto actual=download(d,layout,input.size());
  film.copy_from_device();healthy(d);d.download(uintptr_t(d.state.queue_counter),&counter,sizeof(counter));
  // Judges the GPU result against one oracle result; every mismatch is collected in misses.
  auto judge=[&](const std::vector<IntegratorStateCPU>&oracle,const std::vector<float>&oracle_film,Metrics &mm,std::vector<Miss>&misses){
    auto number=[&](float a,float e,const std::string &where,int path,int kind){double error=std::abs(double(a)-e);if(error>mm.maximum){mm.maximum=error;mm.maximum_actual=a;mm.maximum_expected=e;mm.maximum_field=where;}mm.maximum_bound_ratio=std::max(mm.maximum_bound_ratio,error/(5e-5+2e-4*std::abs(double(e))));mm.floats++;mm.strict+=error>1e-7+1e-7*std::abs(double(e));
      if(!(std::isfinite(a)&&std::isfinite(e)&&error<=5e-5+2e-4*std::abs(double(e))))misses.push_back({path,kind,false,label+" "+where+" actual="+std::to_string(a)+" expected="+std::to_string(e)});};
    for(auto &f:layout)for(size_t i=0;i<oracle.size();i++){
      auto a=reinterpret_cast<const char*>(&actual[i])+f.offset;auto e=reinterpret_cast<const char*>(&oracle[i])+f.offset;
      if(f.floating){for(size_t k=0;k<f.stride;k+=4){float av,ev;std::memcpy(&av,a+k,4);std::memcpy(&ev,e+k,4);number(av,ev,f.name+" path="+std::to_string(i)+" component="+std::to_string(k/4),int(i),0);}}
      else{if(std::memcmp(a,e,f.stride))misses.push_back({int(i),0,f.name=="path.queued_kernel",label+" integer "+f.name+" path="+std::to_string(i)});mm.integers++;}
    }
    for(size_t i=0;i<count;i++)number(film[i],oracle_film[i],"film="+std::to_string(i),-1,1);
    IntegratorQueueCounter expected_counter{};for(int i:ids){auto kernel=oracle[i].path.queued_kernel;if(kernel)expected_counter.num_queued[kernel]++;}
    if(std::memcmp(&counter,&expected_counter,sizeof(counter)))misses.push_back({-1,2,false,label+" queue counters"});
  };
  std::vector<Miss> misses;judge(expected,wanted,m,misses);
#if defined(CBC_BSDF_FIXTURE)
  if(!misses.empty()){
    const auto velvet_list=original_surface_velvet_paths(scene.dscene,ids,input);const std::set<int> velvet(velvet_list.begin(),velvet_list.end());
    std::set<int> paths;bool attributable=true,velvet_next_kernel=false;
    for(auto &x:misses){if(x.kind==0){attributable&=velvet.contains(x.path);paths.insert(x.path);velvet_next_kernel|=x.queued_kernel;}else if(x.kind==1)attributable=false;}
    for(auto &x:misses)if(x.kind==2)attributable&=velvet_next_kernel;
    if(!attributable)std::cerr<<"Velvet rule not applied: a difference outside the state of a path with a velvet closure (film, queue counters without a velvet path's next-kernel difference, or a path without a velvet closure)\n";
    if(attributable){
      auto flushed=input;std::vector<float> flushed_film(count,.125f);
      if(original_surface_flush_to_zero(scene.dscene,ids,flushed,flushed_film)){
        Metrics scratch;std::vector<Miss> remaining;judge(flushed,flushed_film,scratch,remaining);
        if(!remaining.empty())std::cerr<<"Velvet rule not applied: "<<remaining.size()<<" differences remain against the flush-to-zero CPU oracle, first: "<<remaining[0].message<<'\n';
        if(remaining.empty()){
          velvet_rule.evaluations++;velvet_rule.mismatches+=misses.size();velvet_rule.paths+=paths.size();velvet_rule.ftz_checks+=scratch.floats+scratch.integers;
          for(auto &x:misses){velvet_rule.lines.push_back(x.message);std::cerr<<"VELVET-RULE "<<x.message<<'\n';}
          misses.clear();
        }
      }
    }
  }
#endif
  for(auto &x:misses)gate_require(false,x.message);
  m.cases++;m.paths+=ids.size();std::cerr<<"Passed "<<label<<" ("<<ids.size()<<" paths)\n";
}
struct RejectionMetrics {unsigned cases=0;size_t zero_capacity_paths=0;};
static RejectionMetrics rejections(const DeviceInfo &info){
  RejectionMetrics result;
  // One device for every rejection case, so each distinct pipeline compiles once.
  // After each case WebGPUDevice::recover() drops the failed command stream and
  // clears the kernel error word and the sticky error, before that case's scene,
  // scheduler and buffers are released; every case still builds its own scene.
  Stats stats;Profiler profiler;auto owner=Device::create(info,stats,profiler,true);auto &d=require_webgpu_device(owner.get(),"surface_gate device creation");
  for(unsigned test=0;test<21;test++){
    SceneParams params;params.bvh_layout=BVH_LAYOUT_BVH2;params.bvh_type=BVH_TYPE_STATIC;params.use_texture_cache=false;Scene scene(params,&d);prepare(scene);
    for(auto shader:scene.shaders)shader->set_emission_sampling_method(EMISSION_SAMPLING_NONE);
    Progress progress;scene.device_update(&d,progress);healthy(d);auto &ds=scene.dscene;auto &data=ds.data;configure(data);d.const_copy_to("data",&data,sizeof(data));
    bool cancelled=false;Scheduler scheduler(&d,scene.film,&ds,&cancelled);scheduler.alloc_work_memory();scheduler.init_execution();healthy(d);auto layout=fields(d);
    std::vector<IntegratorStateCPU> states(scheduler.capacity());std::vector<int> ids;
    if(test==20){
      // Preserve every path and its original positive-case initialization. Global
      // zero capacity is outside native Scene output and makes CPU sampling unsafe.
      ids=initialize_paths(scene,states);result.zero_capacity_paths=ids.size();
      require(ids.size()==3*17*GRAPH_COUNT,"Zero-capacity rejection lost fixture paths");
    }else{
      states_for(scene,states);auto first=states[0];std::fill(states.begin(),states.end(),IntegratorStateCPU{});states[0]=first;
      states[0].path.continuation_probability=1;states[0].path.throughput=make_float3(.5,.6,.7);states[0].path.min_ray_pdf=FLT_MAX;
      ids.push_back(test==11?scheduler.capacity():0);
    }
    auto &state=states[0];
    std::string reason="reported invalid data";
    if(test==0){data.integrator.use_direct_light=1;reason="native light distribution";}
    if(test==1){data.integrator.use_light_mis=1;data.integrator.use_light_tree=1;data.integrator.use_direct_light=1;reason="Missing native light tree";}
    if(test==2){data.kernel_features|=KERNEL_FEATURE_PATH_GUIDING;reason="optional integration";}
    // Biased ray marching is implemented; a volume stack size below two stays a volume rejection.
#if CBC_BSDF_FIXTURE==4
    // The hair fixture has curves: a volume with curves is its own refusal.
    if(test==3){data.kernel_features|=KERNEL_FEATURE_VOLUME;data.volume_stack_size=1;reason="volume";}
#else
    if(test==3){data.kernel_features|=KERNEL_FEATURE_VOLUME;data.volume_stack_size=1;reason="volume stack size";}
#endif
    // The data passes are implemented (FILM_DATA_PASSES); a path guiding pass (outside the scope) is refused by name.
    if(test==4){data.film.pass_flag=PASSMASK(GUIDING_COLOR);reason="film pass guiding_color";}
    // Glossy filtering, the denoising features and shadow linking with every combination (AO included) are implemented; shadow
    // linking with path guiding (outside the scope) stays refused.
    if(test==5){data.kernel_features|=KERNEL_FEATURE_SHADOW_LINKING|KERNEL_FEATURE_PATH_GUIDING;reason="optional integration";}
    if(test==6){data.max_closures=MAX_CLOSURE+1;reason="closure capacity";}
    if(test==7){data.film.pass_combined=data.film.pass_stride-3;reason="pass offset";}
    if(test==8)state.path.render_pixel_index=1;
    if(test==9)state.path.queued_kernel=DEVICE_KERNEL_INTEGRATOR_INTERSECT_CLOSEST;
    if(test==10)state.path.flag=PATH_RAY_SUBSURFACE;
    // Every finite shading offset is implemented; a NaN multiplier is rejected before dispatch.
    if(test==12){ds.objects[state.isect.object].shadow_terminator_shading_offset=std::numeric_limits<float>::quiet_NaN();ds.objects.copy_to_device();reason="shadow terminator shading offset";}
    if(test==13){data.integrator.distribution_pdf_triangles=-1;reason="Invalid native triangle selection probability";}
    if(test==14){data.integrator.sampling_pattern=999;reason="sampling pattern";}
    if(test==15)reason="Incomplete surface";
    if(test==16){ds.svm_nodes[(ds.tri_shader[state.isect.prim]&SHADER_MASK)*4]=NODE_NUM;ds.svm_nodes.copy_to_device();}
    if(test==17)state.isect.object=ds.objects.size();
    if(test==18){ds.objects[state.isect.object].lightgroup=16;ds.objects.copy_to_device();}
    if(test==19){data.integrator.sample_clamp_direct=-1;reason="surface clamp";}
    if(test==20){data.max_closures=0;reason="closure capacity";}
    d.const_copy_to("data",&data,sizeof(data));upload(d,layout,states);
    device_vector<float> film(&d,"surface_negative_film",MEM_READ_WRITE);film.alloc((test==20?193:1)*data.film.pass_stride);std::fill_n(film.data(),film.size(),.125f);film.copy_to_device();
    device_vector<int> indices(&d,"surface_negative_indices",MEM_READ_WRITE);indices.alloc(ids.size());std::copy(ids.begin(),ids.end(),indices.data());indices.copy_to_device();
    IntegratorQueueCounter before{};before.num_queued[test==20?DEVICE_KERNEL_INTEGRATOR_SHADE_SURFACE:state.path.queued_kernel]=ids.size();d.upload(uintptr_t(d.state.queue_counter),&before,sizeof(before));
    auto queue=d.gpu_queue_create();int n=test==15?2:int(ids.size());DeviceKernelArguments args;args.add(&indices.device_pointer);args.add(&film.device_pointer);args.add(&n);
    bool accepted=queue->enqueue(DEVICE_KERNEL_INTEGRATOR_SHADE_SURFACE,test==20?n+63:1,args);if(accepted)accepted=queue->synchronize();
    require(!accepted&&d.error_message().find(reason)!=std::string::npos,"Surface rejection "+std::to_string(test)+": "+d.error_message());
    // Read directly after the intentional error; Device::guard remains sticky.
    for(auto &f:layout){std::vector<uint8_t> actual(states.size()*f.stride);d.download(f.address,actual.data(),actual.size());
      for(size_t i=0;i<states.size();i++)require(!std::memcmp(actual.data()+i*f.stride,reinterpret_cast<const char*>(&states[i])+f.offset,f.stride),"Rejected surface changed path state");}
    std::vector<float> after(film.size());d.download(film.device_pointer,after.data(),after.size()*4);require(std::all_of(after.begin(),after.end(),[](float x){return x==.125f;}),"Rejected surface changed film");
    IntegratorQueueCounter counter{};d.download(uintptr_t(d.state.queue_counter),&counter,sizeof(counter));require(!std::memcmp(&counter,&before,sizeof(counter)),"Rejected surface changed counters");
    std::string recovery;require(d.recover(recovery),"Surface rejection "+std::to_string(test)+" recovery: "+recovery);
    result.cases++;
  }return result;
}
int main(int argc,char **argv){TaskScheduler::init(1);int status=0;try{
  require(argc==2,"Usage: surface_gate OUTPUT_PREFIX");auto infos=Device::available_devices(DEVICE_MASK_WEBGPU);require(infos.size()==1,"Missing WebGPU adapter");
  Stats stats;Profiler profiler;auto owner=Device::create(infos[0],stats,profiler,true);auto &d=require_webgpu_device(owner.get(),"surface_gate device creation");Metrics m;
  {
    SceneParams params;params.bvh_layout=BVH_LAYOUT_BVH2;params.bvh_type=BVH_TYPE_STATIC;params.use_texture_cache=false;
    Scene scene(params,&d);prepare(scene);for(auto shader:scene.shaders)shader->set_emission_sampling_method(EMISSION_SAMPLING_NONE);Progress progress;scene.device_update(&d,progress);healthy(d);require(!progress.get_error(),"Surface scene preparation failed");
    auto &data=scene.dscene.data;configure(data);d.const_copy_to("data",&data,sizeof(data));const auto original=data;
    bool cancelled=false;Scheduler scheduler(&d,scene.film,&scene.dscene,&cancelled);scheduler.alloc_work_memory();scheduler.init_execution();healthy(d);auto layout=fields(d);
    std::vector<IntegratorStateCPU> initial(scheduler.capacity());auto ids=initialize_paths(scene,initial);
    std::ofstream(std::string(argv[1])+".wgsl")<<surface_source();
    evaluate(d,scene,layout,initial,ids,"Compiled materials",m);
#if defined(CBC_PRINCIPLED_FIXTURE) && CBC_PRINCIPLED_FIXTURE>=2
    // The dispersion fixtures: case 27 (glossy filtering) and the cases 28 to 32 below.
    constexpr unsigned test_count=33;
#elif defined(CBC_BSDF_FIXTURE)
    // Case 27: glossy filtering (integrator filter_glossy) over spread min_ray_pdf values.
    constexpr unsigned test_count=28;
#elif defined(CBC_GLASS_FIXTURE) || defined(CBC_PRINCIPLED_FIXTURE)
    constexpr unsigned test_count=27;
#elif defined(CBC_MICROFACET_FIXTURE)
    constexpr unsigned test_count=20;
#else
    constexpr unsigned test_count=16;
#endif
    for(unsigned test=0;test<test_count;test++){
      if(test==12)continue; // Full zero-capacity fixture is rejection case 20.
      data=original;auto states=initial;
      for(int i:ids){auto &s=states[i];
        if(test==0)s.path.continuation_probability=.25f;
        if(test==1)s.path.continuation_probability=0;
        if(test==2)s.path.flag|=PATH_RAY_TERMINATE_ON_NEXT_SURFACE;
        if(test==3)s.path.flag|=PATH_RAY_TERMINATE_AFTER_TRANSPARENT;
        if(test>=4&&test<=6){s.path.bounce=test-3;s.path.flag=PATH_RAY_SURFACE_PASS|PATH_RAY_REFLECT;s.path.visibility=PATH_RAY_VISIBILITY_DIFFUSE;}
        if(test==7){s.path.bounce=data.integrator.max_bounce-1;s.path.diffuse_bounce=data.integrator.max_diffuse_bounce-1;s.path.transmission_bounce=data.integrator.max_transmission_bounce-1;s.path.transparent_bounce=data.integrator.transparent_max_bounce-1;}
      }
      if(test==8){data.integrator.sample_clamp_direct=.2f;data.integrator.sample_clamp_indirect=.1f;}
      if(test==9)data.integrator.filter_closures=FILTER_CLOSURE_DIFFUSE;
      if(test==10)data.integrator.filter_closures=FILTER_CLOSURE_TRANSPARENT;
      if(test==11)data.integrator.filter_closures=FILTER_CLOSURE_EMISSION;
      if(test==13)data.max_closures=1;
      if(test==14)data.film.light_pass_flag=0;
      if(test==15)data.background.transparent_roughness_squared_threshold=-1;
#if defined(CBC_MICROFACET_FIXTURE) || defined(CBC_GLASS_FIXTURE) || defined(CBC_PRINCIPLED_FIXTURE) || defined(CBC_BSDF_FIXTURE)
      if(test==16)data.integrator.filter_closures=FILTER_CLOSURE_GLOSSY;
      if(test==17){for(int i:ids){states[i].path.glossy_bounce=data.integrator.max_glossy_bounce-1;}}
      if(test==18||test==19){data.integrator.caustics_reflective=0;
        for(int i:ids)states[i].path.visibility=test==18?PATH_RAY_VISIBILITY_DIFFUSE:PATH_RAY_VISIBILITY_GLOSSY;}
#endif
#if defined(CBC_GLASS_FIXTURE) || defined(CBC_PRINCIPLED_FIXTURE) || defined(CBC_BSDF_FIXTURE)
      if(test==20)data.integrator.filter_closures=FILTER_CLOSURE_TRANSMISSION;
      if(test==21)data.integrator.filter_closures=FILTER_CLOSURE_GLOSSY|FILTER_CLOSURE_TRANSMISSION;
      if(test>=22&&test<=25){data.integrator.caustics_reflective=(test-22)&1;data.integrator.caustics_refractive=((test-22)>>1)&1;for(int i:ids)states[i].path.visibility=PATH_RAY_VISIBILITY_DIFFUSE;}
      if(test==26)data.background.transparent_roughness_squared_threshold=.01f;
      if(test==27){data.integrator.filter_glossy=1.0f/.8f;
        for(int i:ids){const float pdfs[]={FLT_MAX,1e-4f,.05f,.2f,.5f,.79f,.8f,1.5f,4.f,30.f};states[i].path.min_ray_pdf=pdfs[i%10];}}
#endif
#if defined(CBC_PRINCIPLED_FIXTURE) && CBC_PRINCIPLED_FIXTURE>=2
      // Dispersion. 28 to 30: shader_setup_wavelength's draw (path_rng_1D) with the other sampling patterns of the kernel
      // data: Sobol-Burley, pure blue noise, and blue noise with its own first sample (the fixture has paths at sample 0).
      // 31: every path is monochromatic already (no weight is applied); 32: none is (every dispersive path gets it).
      if(test==28)data.integrator.sampling_pattern=SAMPLING_PATTERN_SOBOL_BURLEY;
      if(test==29)data.integrator.sampling_pattern=SAMPLING_PATTERN_BLUE_NOISE_PURE;
      if(test==30){data.integrator.sampling_pattern=SAMPLING_PATTERN_BLUE_NOISE_FIRST;data.integrator.blue_noise_sequence_length-=1;}
      if(test==31){for(int i:ids){states[i].path.flag|=PATH_RAY_SPECTRAL;}}
      if(test==32){for(int i:ids){states[i].path.flag&=~uint32_t(PATH_RAY_SPECTRAL);}}
#endif
      d.const_copy_to("data",&data,sizeof(data));evaluate(d,scene,layout,states,ids,"Surface case "+std::to_string(test),m);
    }
    data=original;d.const_copy_to("data",&data,sizeof(data));
    auto dense=initial;std::vector<int> dense_ids;for(size_t i=0;i<ids.size();i++){dense[i]=initial[ids[i]];dense_ids.push_back(i);}evaluate(d,scene,layout,dense,dense_ids,"Dense dispatch",m,true);
    evaluate(d,scene,layout,initial,{},"Zero work",m);
  }
  require(gate_mismatches==0,std::to_string(gate_mismatches)+" mismatches (CODEBRIX_GATE_ALL_MISMATCHES)");
  require(stats.mem_used==0,"Surface Cycles allocation leak");auto rejected=rejections(infos[0]);std::ofstream(std::string(argv[1])+".adapter.txt")<<d.gpu.adapter_name;std::ofstream(std::string(argv[1])+".library.txt")<<d.gpu.library_path;
#if defined(CBC_BSDF_FIXTURE)
  // The differences the velvet rule accepted, every one, beside the report (and on stderr as VELVET-RULE lines).
  {std::ofstream lines(std::string(argv[1])+".velvet-rule.txt");for(auto &line:velvet_rule.lines)lines<<line<<'\n';}
  const std::string velvet_json=",\"velvetSubnormalRule\":{\"evaluations\":"+std::to_string(velvet_rule.evaluations)+",\"normalCpuMismatches\":"+std::to_string(velvet_rule.mismatches)+
    ",\"paths\":"+std::to_string(velvet_rule.paths)+",\"ftzDazOracleChecks\":"+std::to_string(velvet_rule.ftz_checks)+",\"ftzDazOracleMismatches\":0}";
#else
  const std::string velvet_json;
#endif
  std::cout<<std::setprecision(17)<<"{\"passed\":true,\"originalCpuSurfaceIntegrator\":true,\"cases\":"<<m.cases<<",\"paths\":"<<m.paths<<",\"integerChecks\":"<<m.integers<<",\"floatChecks\":"<<m.floats<<",\"strictFloatFailures\":"<<m.strict<<",\"maximumAbsoluteError\":"<<m.maximum<<",\"maximumErrorField\":\""<<m.maximum_field<<"\",\"maximumErrorActual\":"<<m.maximum_actual<<",\"maximumErrorExpected\":"<<m.maximum_expected<<",\"maximumPracticalToleranceRatio\":"<<m.maximum_bound_ratio<<",\"invalidCasesRejected\":"<<rejected.cases<<",\"zeroCapacityPathsRejected\":"<<rejected.zero_capacity_paths<<",\"cyclesAllocationBytesAfterCleanup\":"<<stats.mem_used<<velvet_json<<",\"pipelineReport\":"<<ccl::pipeline_process_report_json()<<"}\n";
}catch(const std::exception &e){std::cerr<<e.what()<<'\n';status=1;}TaskScheduler::exit();return status;}
