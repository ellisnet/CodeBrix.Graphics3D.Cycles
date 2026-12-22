// Copyright (c) 2026 Jeremy Ellis and contributors
// SPDX-License-Identifier: Apache-2.0
#include "wavefront_test.h"
#include "closest_reference.h"
#include "background_reference.h"
#include "light_reference.h"
#include "wavefront.h"
#include "reference_policy.h"
#include "scene/scene.h"
#include "scene/background.h"
#include "scene/camera.h"
#include "scene/integrator.h"
#include "scene/light.h"
#include "scene/mesh.h"
#ifdef CODEBRIX_TRIANGLE_LIGHT_GATE
#include "object_motion_fixture.h"
#include "deforming_motion_fixture.h"
#endif
#include "scene/object.h"
#include "scene/shader_graph.h"
#include "scene/shader_nodes.h"
#include "util/progress.h"
#include "util/task.h"
#include <algorithm>
#include <cmath>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <numeric>
using namespace ccl;
using namespace wavefront_test;
struct Metrics {uint64_t inside_highlights=0,highlights=0,cases=0,guards=0,paths=0,lamp_hits=0,continued=0,terminated=0,exact=0,numeric=0,film=0,strict=0,default_spread=0,other_spread=0;double maximum=0;};
static void numeric(float actual,float expected,Metrics &m,const std::string &where){
  const double error=std::abs(double(actual)-expected);m.numeric++;m.maximum=std::max(m.maximum,error);m.strict+=error>1e-7+1e-7*std::abs(double(expected));
  require(std::isfinite(actual)&&std::isfinite(expected)&&error<=5e-5+2e-4*std::abs(double(expected)),where+" got="+std::to_string(actual)+" expected="+std::to_string(expected));
}
static void fixture(Scene &scene){
  scene.integrator->set_use_guiding(false);scene.integrator->set_use_light_tree(false);scene.integrator->set_use_adaptive_sampling(false);scene.film->set_use_sample_count(false);
  scene.camera->set_full_width(64);scene.camera->set_full_height(1);scene.camera->set_screen_size(64,1);scene.camera->compute_auto_viewplane();
  auto world_graph=make_unique<ShaderGraph>();auto bg=world_graph->create_node<BackgroundNode>();bg->set_color(zero_float3());world_graph->connect(bg->output("Background"),world_graph->output()->input("Surface"));
  auto world=scene.create_node<Shader>();world->set_graph(std::move(world_graph));world->tag_update(&scene);scene.background->set_shader(world);
  auto graph=make_unique<ShaderGraph>();auto emission=graph->create_node<EmissionNode>();emission->set_color(make_float3(.8,.5,.25));emission->set_strength(1);
  graph->connect(emission->output("Emission"),graph->output()->input("Surface"));auto shader=scene.create_node<Shader>();shader->set_graph(std::move(graph));shader->tag_update(&scene);
#ifdef CODEBRIX_TRIANGLE_LIGHT_GATE
  scene.integrator->set_motion_blur(true);scene.camera->set_shuttertime(.6f);
  for(int i=0;i<6;i++){
    auto mesh=scene.create_node<Mesh>();array<Node*> slots;slots.push_back_slow(shader);mesh->set_used_shaders(slots);mesh->resize_mesh(3,1);
    const float3 vertices[]={make_float3(-1.1f,-.8f,0),make_float3(1.3f,-.7f,0),make_float3(-.2f,1.2f,0)};
    std::copy_n(vertices,3,mesh->get_position_for_write());for(int k=0;k<3;k++)mesh->get_triangles()[k]=k;
    mesh->get_shader()[0]=0;mesh->get_smooth()[0]=false;mesh->tag_triangles_modified();
    auto object=scene.create_node<Object>();object->set_geometry(mesh);
    object->set_tfm(transform_translate(make_float3(i*2.8f-6,0,4))*transform_scale(make_float3(i%2?-1.2f:1.f,.7f+.2f*i,1.f)));
    if(i==4)object_motion_fixture(scene,*object,1);
    if(i==5)deforming_motion_fixture(scene,*object,1);
    if(i==2){auto instance=scene.create_node<Object>();instance->set_geometry(mesh);instance->set_tfm(transform_translate(make_float3(0,2,6))*transform_scale(make_float3(.8,1.4,.6)));}
  }
  shader->set_emission_sampling_method(EMISSION_SAMPLING_FRONT_BACK);
#else
  for(int i=0;i<4;i++){
#ifdef CODEBRIX_BROAD_LIGHT_GATE
    Light *light;if(i<2){auto spot=scene.create_node<SpotLight>();spot->set_radius(i==0?1.25f:.8f);spot->set_is_sphere(i==0);spot->set_angle(.9f);spot->set_smooth(.2f);light=spot;}
    else{auto area=scene.create_node<AreaLight>();area->set_sizeu(1.5f);area->set_sizev(i==2?.8f:1.5f);area->set_ellipse(i==3);area->set_spread(i==2?M_PI_F:.8f);area->set_normalize(i==3);light=area;}
#else
    Light *light;if(i<2){auto point=scene.create_node<PointLight>();point->set_radius(i==0?1.25f:.8f);point->set_is_sphere(i==0);light=point;}
    else{auto sun=scene.create_node<SunLight>();sun->set_angle(i==2?.6f:0.f);sun->set_normalize(false);light=sun;}
#endif
    light->set_use_mis(true);light->set_strength(make_float3(2,3,4));array<Node*> slots;slots.push_back_slow(shader);light->set_used_shaders(slots);
    auto object=scene.create_node<Object>();object->set_geometry(light);object->set_tfm(transform_translate(make_float3(i*3.f,0,4)));
  }
#ifdef CODEBRIX_BROAD_LIGHT_GATE
  // An area light whose u axis length underflows to zero (size 1e-23; native/DEVICE.md, item 148): enabled by the host, every
  // sample of it rejected by the pinned spread clamp; the probe compares that validity exactly.
  {auto area=scene.create_node<AreaLight>();area->set_sizeu(1e-23f);area->set_sizev(1.2f);area->set_spread(1.1f);
    area->set_use_mis(true);area->set_strength(make_float3(2,3,4));array<Node*> slots;slots.push_back_slow(shader);area->set_used_shaders(slots);
    auto object=scene.create_node<Object>();object->set_geometry(area);object->set_tfm(transform_translate(make_float3(4.5f,1.5f,4)));}
  // A spot light with a steep blend (smooth 0.001: spot_smooth about 1e4), and probe states in its blend band (probe_states):
  // there a last bit of the light direction moves the attenuation by about 1e-3, so the probe fails with the other
  // platform's arithmetic (CODEBRIX_CYCLES_WGSL_ARITHMETIC=arm64-scalar against the x64 reference), as a negative control must.
  {auto spot=scene.create_node<SpotLight>();spot->set_radius(1e-4f);spot->set_is_sphere(false);spot->set_angle(.9f);spot->set_smooth(.001f);
    spot->set_use_mis(true);spot->set_strength(make_float3(2,3,4));array<Node*> slots;slots.push_back_slow(shader);spot->set_used_shaders(slots);
    auto object=scene.create_node<Object>();object->set_geometry(spot);object->set_tfm(transform_translate(make_float3(-3.f,0,4)));}
#endif
  for(auto shader:scene.shaders)shader->set_emission_sampling_method(EMISSION_SAMPLING_NONE);
#endif
}
// The fixed probe path states of this gate.
static constexpr unsigned probe_state_count=4096;
static std::vector<IntegratorStateCPU> probe_states(){
  const unsigned count=probe_state_count;std::vector<IntegratorStateCPU> states(count);
  for(unsigned i=0;i<count;i++){auto &s=states[i];s.path.sample=i%64;s.path.rng_pixel=i*2654435761u;s.path.rng_offset=32*(i%4);s.path.bounce=i%3;
    s.path.flag=(i%2)?PATH_RAY_MIS_HAD_TRANSMISSION:0;s.ray.time=float(i%17)/16.f;
    s.ray.P=make_float3(float(i%23)-5.f,float((i/23)%17)*.5f-4.f,4.f-(.1f+float(i%31)*.2f));
    s.ray.D=normalize(make_float3(.3f*(int(i%5)-2),.2f*(int(i%7)-3),i%11?1.f:-1.f));
#ifdef CODEBRIX_BROAD_LIGHT_GATE
    // Every eighth state in the steep spot's blend band (fixture): cos(theta) to the spot's axis 5e-6 to 9.5e-5 above
    // cos(0.45), at distances 1 to 4, facing the light.
    if(i%8==7){const unsigned k=i/8;const float c=cosf(.45f)+5e-6f+9e-5f*float(k%64)/64.f,sn=sqrtf(1-c*c),phi=.37f*float(k),d=1.f+.05f*float(k%61);
      const float3 S=make_float3(-3.f,0,4);s.ray.P=S+d*make_float3(sn*cosf(phi),sn*sinf(phi),-c);s.ray.D=normalize(S-s.ray.P);}
#endif
  }
  return states;
}
// Scene exchange and the CPU reference; AFTER_EXCHANGE uploads the states when the gate goes on to GPU work.
template<typename AfterExchange> static std::vector<float> probe_reference(Scene &scene,std::vector<IntegratorStateCPU> &states,const char *prefix,bool &exchange_only,std::vector<float> &local,AfterExchange &&after_exchange){
  const unsigned count=unsigned(states.size());
  // Scene exchange (reference_policy.h): dump or load the prepared tables and the path-state
  // fields set above (the directions carry this host's float3 normalization).
  struct PathInput {uint32_t sample,rng_pixel,rng_offset,bounce,flag;float time,P[3],D[3];};
  std::vector<PathInput> inputs(count);
  for(unsigned i=0;i<count;i++){const auto &s=states[i];inputs[i]={s.path.sample,s.path.rng_pixel,s.path.rng_offset,uint32_t(s.path.bounce),s.path.flag,s.ray.time,{s.ray.P.x,s.ray.P.y,s.ray.P.z},{s.ray.D.x,s.ray.D.y,s.ray.D.z}};}
  exchange_only=reference_policy::exchange_scene(scene.dscene,"samples",{{"paths",inputs.data(),inputs.size()*sizeof(PathInput)}});
  if(reference_policy::reference_only())for(unsigned i=0;i<count;i++){auto &s=states[i];const auto &in=inputs[i];
    s.path.sample=in.sample;s.path.rng_pixel=in.rng_pixel;s.path.rng_offset=in.rng_offset;s.path.bounce=in.bounce;s.path.flag=in.flag;s.ray.time=in.time;
    s.ray.P=make_float3(in.P[0],in.P[1],in.P[2]);s.ray.D=make_float3(in.D[0],in.D[1],in.D[2]);}
  if(!exchange_only)after_exchange();
  local=original_light_samples(scene.dscene,states);reference_policy::record_local("samples",local);
  // Pass/fail reference: local, or the imported correctly rounded one (reference_policy.h).
  return reference_policy::resolve("samples",local,std::string(prefix)+".reference-diagnostic.jsonl");
}
// CODEBRIX_CYCLES_EXCHANGE_CPU_DEVICE (reference_policy.h): the exchange pass with no WebGPU adapter.
static void cpu_device_exchange_pass(const char *prefix){
  auto infos=Device::available_devices(DEVICE_MASK_CPU);require(!infos.empty(),"Missing CPU device");
  Stats stats;Profiler profiler;auto owner=Device::create(infos[0],stats,profiler,true);bool exchange_only=false;
  {
    SceneParams params;params.bvh_layout=BVH_LAYOUT_BVH2;params.use_texture_cache=false;Scene scene(params,owner.get());fixture(scene);Progress progress;scene.device_update(owner.get(),progress);require(!progress.get_error(),"Emitter scene preparation failed");
    auto states=probe_states();std::vector<float> local;probe_reference(scene,states,prefix,exchange_only,local,[]{});require(exchange_only,"The CPU device supports only the exchange passes");
  }
  require(stats.mem_used==0,"Emitter test leaked allocations");
  std::cout<<"{\"passed\":true,\"sceneExchangeOnly\":\""<<(reference_policy::prepare_only()?"dump":"reference")<<"\",\"cpuDevice\":true,\"cyclesAllocationBytesAfterCleanup\":"<<stats.mem_used<<"}\n";
}
int main(int argc,char **argv){TaskScheduler::init(1);int status=0;try{
  reference_policy::use_reference_oracle_arithmetic();
  require(argc==2,"Usage: emitter_sample_gate OUTPUT_PREFIX");
  if(reference_policy::cpu_device_exchange()){cpu_device_exchange_pass(argv[1]);TaskScheduler::exit();return 0;}
  auto infos=Device::available_devices(DEVICE_MASK_WEBGPU);require(infos.size()==1,"Missing WebGPU adapter");
  Stats stats;Profiler profiler;auto owner=Device::create(infos[0],stats,profiler,true);auto &d=require_webgpu_device(owner.get(),"emitter_sample_gate device creation");Metrics metrics;bool exchange_only=false;
  {
    SceneParams params;params.bvh_layout=BVH_LAYOUT_BVH2;params.use_texture_cache=false;Scene scene(params,&d);fixture(scene);Progress progress;scene.device_update(&d,progress);healthy(d);require(!progress.get_error(),"Emitter scene preparation failed");
    bool cancelled=false;Scheduler scheduler(&d,scene.film,&scene.dscene,&cancelled);scheduler.alloc_work_memory();scheduler.init_execution();healthy(d);const auto layout=fields(d);
    auto states=probe_states();const unsigned count=probe_state_count;
    std::vector<float> local;const auto expected=probe_reference(scene,states,argv[1],exchange_only,local,[&]{upload(d,layout,states);});
    if(!exchange_only){
    device_vector<float> output(&d,"emitter_samples",MEM_READ_WRITE);output.alloc(expected.size()+16);std::fill_n(output.data(),output.size(),-1234.f);output.copy_to_device();
#ifdef CODEBRIX_TRIANGLE_LIGHT_GATE
    constexpr unsigned probe_group_size=1;
    // The Adreno 640 (Pixel 4 XL) driver resets the GPU (device lost) when one
    // submission runs past about two seconds. The triangle probe at workgroup size 1
    // takes about 1 ms per invocation there (4 s for all samples in one dispatch), so
    // it runs in slices of 256 invocations, each synchronized and its error word
    // checked before the next. Every invocation computes exactly what it did in one
    // dispatch: the slice start (p[30]) only offsets the invocation index.
    constexpr unsigned probe_slice=256;
#else
    constexpr unsigned probe_group_size=64;
    constexpr unsigned probe_slice=count;
#endif
    // The probe compiles the surface module specialized to this scene, exactly as
    // the device does (pipelines.h): the unspecialized module with emissive-triangle
    // sampling crashed the Intel Mesa 25.0.7 compiler on every cold compile.
    ShaderFeatures probe_regions=SF_NONE;
#ifdef CODEBRIX_BROAD_LIGHT_GATE
    // The fixture has no geometry: the probe's states are placed by hand, some of them inside the sphere light, so the
    // region the device selects from the BVH (SF_LIGHT_SPHERE_INSIDE, pipelines.h) is selected here. Negative control:
    // CODEBRIX_EMITTER_GATE_SPHERE_INSIDE=0 leaves it out, and the highlight check of the inside samples must then fail.
    // It is added to this module's features, not to the device's: shader_features takes that bit again from the BVH.
    if(const char *inside=std::getenv("CODEBRIX_EMITTER_GATE_SPHERE_INSIDE");!inside||std::string(inside)!="0")probe_regions|=SF_LIGHT_SPHERE_INSIDE;
#endif
    const std::string source=specialize_wgsl(surface_source(),d.shader_features()|probe_regions|(debug_output_mode()?SF_DEBUG_OUTPUT:SF_NONE))+
      "const EMITTER_PROBE_GROUP_SIZE:u32="+std::to_string(probe_group_size)+"u;\n"+R"WGSL(
@compute @workgroup_size(EMITTER_PROBE_GROUP_SIZE) fn emitter_sample_probe(@builtin(global_invocation_id) invocation:vec3<u32>){
 svm_invocation(invocation.x);let id=vec3<u32>(invocation.x+p(30u),invocation.y,invocation.z);if(id.x>=p(1u)){return;}var sd:SurfaceData;sd.time=heap_float(state_address(S_ray_time,id.x,4u));sd.P=heap_vec3(state_address(S_ray_P,id.x,12u));sd.N=heap_vec3(state_address(S_ray_D,id.x,12u));var r:SvmResult;
 if((state_word(S_path_flag,id.x)&PATH_RAY_MIS_HAD_TRANSMISSION)!=0u){r.runtime_flag=SR_BSDF_HAS_TRANSMISSION;}
 triangle_light_prefill(id.x,sd,false,true);let ls=light_sample_native(id.x,sd,r);let at=p(4u)+id.x*48u;let valid=ls.pdf>0.0;store_word(at,bitcast<u32>(select(0.0,1.0,valid)));
 if(valid){let values=array<f32,11>(ls.P.x,ls.P.y,ls.P.z,ls.D.x,ls.D.y,ls.D.z,ls.t,ls.pdf,ls.eval_fac,f32(ls.prim),f32(ls.object_id));
 for(var j=0u;j<11u;j++){store_word(at+4u+j*4u,bitcast<u32>(values[j]));}}
})WGSL";
    std::ofstream(std::string(argv[1])+".wgsl")<<source;
    WGPUShaderSourceWGSL code{};code.chain.sType=WGPUSType_ShaderSourceWGSL;code.code={source.data(),source.size()};WGPUShaderModuleDescriptor descriptor{};descriptor.nextInChain=&code.chain;d.gpu.push_scope();cbc::Handle<WGPUShaderModule,wgpuShaderModuleRelease> module(wgpuDeviceCreateShaderModule(d.gpu.get(),&descriptor));d.gpu.pop_scope();auto shader=d.gpu.pipeline(module,d.pipeline_layout,"emitter_sample_probe");
    std::array<uint32_t,32> p{};p[1]=count;p[4]=output.device_pointer+32;p[6]=d.constants.at("data");p[7]=d.constants.at("integrator_state");p[9]=scene.dscene.sample_pattern_lut.device_pointer;p[14]=d.scene_tables();p[17]=d.error_word;
    // Optional diagnostic (CODEBRIX_EMITTER_PROBE_CAPTURE=PREFIX): the probe module, the arena before the dispatch and
    // the parameters of the slice holding invocation CODEBRIX_EMITTER_PROBE_CAPTURE_INDEX (default 0), for arena replays.
    if(const char *capture=std::getenv("CODEBRIX_EMITTER_PROBE_CAPTURE")){
      const char *index=std::getenv("CODEBRIX_EMITTER_PROBE_CAPTURE_INDEX");auto q=p;q[30]=(index?unsigned(std::stoul(index)):0u)/probe_slice*probe_slice;
      std::filesystem::create_directories(std::filesystem::path(capture).parent_path());
      auto staging=d.gpu.buffer(d.arena_bytes,WGPUBufferUsage_CopyDst|WGPUBufferUsage_MapRead);wgpuCommandEncoderCopyBufferToBuffer(d.commands(),d.arena,0,staging,0,d.arena_bytes);d.flush();
      std::vector<uint8_t> arena(d.arena_bytes);d.gpu.read(staging,arena.data(),arena.size());std::ofstream(std::string(capture)+".wgsl")<<source;
      std::ofstream(std::string(capture)+".arena.bin",std::ios::binary).write(reinterpret_cast<const char*>(arena.data()),arena.size());
      std::ofstream(std::string(capture)+".params.bin",std::ios::binary).write(reinterpret_cast<const char*>(q.data()),sizeof(q));
      std::ofstream(std::string(capture)+".capture.json")<<"{\"entry\":\"emitter_sample_probe\",\"workgroupSize\":"<<probe_group_size<<",\"outputOffset\":"<<p[4]<<",\"recordBytes\":48,\"errorOffset\":"<<p[17]<<"}\n";
    }
    for(unsigned first=0;first<count;first+=probe_slice){p[30]=first;d.dispatch(p,std::min(probe_slice,count-first),shader,probe_group_size);d.sync();}
    output.copy_from_device();healthy(d);uint error=0;d.download(d.error_word,&error,4);require(error==0,"Emitter shader error");
    auto save=[&](const char *suffix,const float *data,size_t count){std::ofstream f(std::string(argv[1])+suffix,std::ios::binary);f.write(reinterpret_cast<const char*>(data),count*4);};
    save(".reference.bin",local.data(),local.size());save(".actual.bin",output.data()+8,expected.size());
    unsigned valid=0;for(unsigned i=0;i<count;i++){const auto at=i*12;require(output[at+8]==expected[at],"Emitter validity differs index="+std::to_string(i));metrics.exact++;if(!expected[at])continue;valid++;
      for(unsigned j=1;j<12;j++)numeric(output[at+j+8],expected[at+j],metrics,"Emitter sample="+std::to_string(i)+" field="+std::to_string(j));}
    for(unsigned i=0;i<8;i++)require(output[i]==-1234.f&&output[output.size()-1-i]==-1234.f,"Emitter sample output guard overwritten");
#ifdef CODEBRIX_BROAD_LIGHT_GATE
    // A near-peak GGX highlight (alpha^2 1e-4, the normal 0.0131 rad from the sampled direction, 1 - cos^2 about 1.7e-4) of
    // each sphere light direction sampled from outside the sphere, in bsdf_D's float order on this host for both sides: one last bit of the direction moves
    // it by about 9e-4 relative, beyond the practical criterion, as a rough glass highlight does in a render
    // (native/DEVICE.md, item 152). Directions that are equal bit for bit give equal values.
    auto highlight=[](const float3 normal,const float3 direction){
      const float c=(normal.x*direction.x+normal.y*direction.y)+normal.z*direction.z;const float alpha2=1e-4f;
      const float z=std::min(c*c,1.0f);const float v=(1.0f-z)+alpha2*z;return alpha2/(M_PI_F*(v*v));};
    unsigned inside_highlights=0;
    for(unsigned i=0;i<count;i++){const auto at=i*12;if(!expected[at])continue;
      const unsigned prim=unsigned(expected[at+10]);if(prim>=d.light_records.size())continue;const auto &light=d.light_records[prim];
      if(!((light.type==LIGHT_POINT||light.type==LIGHT_SPOT)&&light.spot.is_sphere))continue;
      // Outside the sphere the cone strategy; inside it (light/point.h point_light_sample, "Inside sphere") the uniform
      // sphere or the cosine hemisphere, in the oracle's order with the scalar sinf and cosf (the LIGHT_SPHERE_INSIDE
      // regions, selected above; native/DEVICE.md, item 152). Both are counted.
      bool inside=false;
      {const float3 delta=states[i].ray.P-make_float3(light.co.x,light.co.y,light.co.z);inside=!(dot(delta,delta)>sqr(light.spot.radius));}
      const double e[3]={expected[at+4],expected[at+5],expected[at+6]};double q[3]={e[2],0.0,-e[0]};
      const double ql=std::sqrt(q[0]*q[0]+q[2]*q[2]);if(ql<1e-3)continue;if(inside)inside_highlights++;
      const double a=std::cos(0.0131),b=std::sin(0.0131);
      const float3 normal=make_float3(float(a*e[0]+b*q[0]/ql),float(a*e[1]),float(a*e[2]+b*q[2]/ql));
      numeric(highlight(normal,make_float3(output[at+12],output[at+13],output[at+14])),highlight(normal,make_float3(e[0],e[1],e[2])),metrics,
              "Emitter sphere highlight sample="+std::to_string(i));metrics.highlights++;}
    require(metrics.highlights>=10,"Insufficient sphere light highlight checks");require(inside_highlights>=1,"No highlight check inside a sphere light");metrics.inside_highlights=inside_highlights;
    // The spread attenuation of the two area lights with a spread (native/DEVICE.md, item 240). AreaLight::copy_to_kernel:
    // `tan_half_spread = spread == M_PI_F ? FLT_MAX : tanf(half_spread)` and `normalize_spread = 1.0f / (tan_half_spread -
    // half_spread)`, for the default spread the subnormal 0x00200000; area_light_eval: `if (klight->area.normalize_spread >
    // 0)` then `ls->eval_fac *= area_light_spread_attenuation(...)`, `max((tan_half_spread - tan_a) * normalize_spread,
    // 0.0f)`, which is FLT_MAX * 2^-128 = 0.99999994 for every tangent below 2^103 (kernel/light/area.h). The default
    // spread's eval_fac is therefore M_1_PI_F * invarea * 0.99999994 on the CPU, and the device's must equal it bit for bit
    // (the tangent's rounding cannot reach it). The other spread (0.8): the CPU's eval_fac follows the same formula from
    // its own direction (tan_angle(-D, Ng), within the gate's numeric criterion), and the device's is judged against it above.
    unsigned default_spread=0,other_spread=0;
    for(unsigned i=0;i<count;i++){const auto at=i*12;if(!expected[at])continue;
      const unsigned prim=unsigned(expected[at+10]);if(prim>=d.light_records.size()||d.light_records[prim].type!=LIGHT_AREA)continue;
      const auto &area=d.light_records[prim].area;if(!(area.tan_half_spread>0.0f)||area.len_u==0.0f||area.len_v==0.0f)continue;
      const float unattenuated=M_1_PI_F*std::fabs(area.invarea);const std::string where=" sample="+std::to_string(i);
      if(area.tan_half_spread==FLT_MAX){
        uint32_t bits;std::memcpy(&bits,&area.normalize_spread,4);require(bits==0x00200000u,"Default spread normalization is not the pinned subnormal");
        const volatile float attenuation=(FLT_MAX-0.0f)*area.normalize_spread;require(attenuation==0.99999994f,"Default spread attenuation");
        require(expected[at+9]==unattenuated*attenuation,"CPU default spread eval_fac"+where);
        require(std::memcmp(&output[at+17],&expected[at+9],4)==0,"Default spread eval_fac differs from the CPU's bit for bit"+where+" got="+std::to_string(output[at+17])+" expected="+std::to_string(expected[at+9]));
        default_spread++;}
      else{require(area.normalize_spread>=FLT_MIN,"Spread normalization");
        const float3 D=make_float3(expected[at+4],expected[at+5],expected[at+6]);const float3 Ng=make_float3(area.dir.x,area.dir.y,area.dir.z);
        const float pinned=unattenuated*std::max((area.tan_half_spread-tan_angle(-D,Ng))*area.normalize_spread,0.0f);
        require(std::abs(double(expected[at+9])-pinned)<=5e-5+2e-4*std::abs(double(pinned)),"CPU spread attenuation"+where);other_spread++;}}
    require(default_spread>=100&&other_spread>=10,"Insufficient spread attenuation checks");metrics.default_spread=default_spread;metrics.other_spread=other_spread;
#endif
    require(valid>100,"Insufficient valid emitter samples");metrics.paths=count;metrics.lamp_hits=valid;
#ifdef CODEBRIX_TRIANGLE_LIGHT_GATE
    const auto saved=d.light_distribution_records;const auto data=d.data;
    // The sampler fixture includes static instanced emitters; the renderer
    // accepts them now that their independent image passes (exact traversal).
    bool accepted=true;try{d.validate_lighting(true);}catch(const std::exception &){accepted=false;}
    require(accepted,"Renderer rejected the validated static-instance emitters");metrics.guards++;
    const char *reasons[]={"Invalid native triangle light distribution","Invalid native triangle light distribution","Invalid native triangle selection probability","Invalid native light CDF"};
    for(unsigned bad=0;bad<4;bad++){
      d.light_distribution_records=saved;d.data=data;
      if(bad==0)d.light_distribution_records[0].object_id=int(d.object_records.size());
      if(bad==1)d.light_distribution_records[0].prim=0x7fffffff;
      if(bad==2)d.data.integrator.distribution_pdf_triangles=-1;
      if(bad==3)d.light_distribution_records[0].totarea=-1;
      bool rejected=false;try{d.validate_lighting(true);}catch(const std::exception &e){rejected=std::string(e.what()).find(reasons[bad])!=std::string::npos;}
      require(rejected,"Triangle light guard did not reject case="+std::to_string(bad));metrics.guards++;
    }d.light_distribution_records=saved;d.data=data;
#else
    const auto saved=d.light_records;const auto saved_data=d.data;
    const auto saved_overflow=d.light_axis_overflow;
    for(unsigned bad=0;bad<11;bad++){d.light_records=saved;d.data=saved_data;d.light_axis_overflow=saved_overflow;std::string reason;
      // An area light axis of zero length (native/DEVICE.md, item 148): the device holds it as a zero axis and renders it, a
      // spread of zero included (the pinned next-event sample is valid with a NaN direction: area_light_spread_attenuation's
      // `(tan_a > 1e-5f) ? 0.0f : M_PI_F`, kernel/light/area.h); an axis of infinities (no NaN) is refused by name, and so is
      // the spread of zero in a scene with volume ray marching (or a heterogeneous volume).
      if(bad==0){d.light_records[2].area.len_u=0;d.light_records[2].area.axis_u=zero_float3();
        bool accepted=true;try{d.validate_lighting(true);}catch(const std::exception &){accepted=false;}
        require(accepted,"Renderer rejected a degenerate area light");metrics.guards++;
        d.light_records[2].area.axis_u=make_float3(std::numeric_limits<float>::infinity(),-std::numeric_limits<float>::infinity(),std::numeric_limits<float>::infinity());
        reason="degenerate area light with an infinite axis";}
      if(bad==1){d.light_records[2].area.len_v=0;d.light_records[2].area.axis_v=zero_float3();d.light_records[2].area.tan_half_spread=0;
        bool accepted=true;try{d.validate_lighting(true);}catch(const std::exception &){accepted=false;}
        require(accepted,"Renderer rejected a degenerate area light with a spread of zero");metrics.guards++;
        d.data.kernel_features|=KERNEL_FEATURE_VOLUME;d.data.integrator.volume_ray_marching=1;reason="degenerate area light with a spread of zero";}
      if(bad==2){d.light_records[2].area.tan_half_spread=-1;reason="Invalid native area";}
      if(bad==3){d.light_records[2].area.invarea=std::numeric_limits<float>::quiet_NaN();reason="Invalid native area";}
      if(bad==4){d.light_records[0].spot.cos_half_larger_spread=2;reason="Invalid native spot";}
      // LIGHT_BACKGROUND is a supported lamp type (environment gate); LIGHT_TRIANGLE never is one (a guard).
      if(bad==5){d.light_records[0].type=LIGHT_TRIANGLE;reason="Invalid native light type";}
      // A background light portal (a record after the lamps, num_portals) with an axis of zero length (item 148): refused when
      // the axis holds no NaN (the pinned record of a zero length is normalize_len's NaN axis; case 10 accepts that one).
      if(bad==6){KernelLight portal=saved[2];portal.area.len_u=0;d.light_records.push_back(portal);d.data.integrator.num_portals=1;
        d.data.integrator.portal_offset=d.data.integrator.num_lights;d.data.background.portal_weight=1;reason="degenerate background light portal";}
      // A valid portal with volume direct light is accepted (native/DEVICE.md, item 106).
      if(bad==7){d.light_records.push_back(saved[2]);d.data.integrator.num_portals=1;d.data.integrator.portal_offset=d.data.integrator.num_lights;
        d.data.background.portal_weight=1;d.data.kernel_features|=KERNEL_FEATURE_VOLUME;d.data.integrator.use_direct_light=1;
        bool accepted=true;try{d.validate_lighting(true);}catch(const std::exception &){accepted=false;}
        require(accepted,"Renderer rejected a valid portal with volume direct light");metrics.guards++;continue;}
      // An axis of zero length with a spread below 1e-5 (tan_half_spread) and volume direct light: accepted when the axis
      // length underflowed (the NaN axis: area_light_valid_ray_segment's angle_almost_zero branch, vl_area_segment) and when it
      // overflowed (the device's copy marks that axis with a length of -0: the whole-line slab, kernel/light/area.h with
      // util/math_intersect.h ray_aabb_intersect). Refused by name: an overflowed axis beside an underflowed one.
      if(bad==8||bad==9){d.light_records[2].area.len_u=0;if(bad==9){d.light_axis_overflow.assign(d.light_records.size(),0);d.light_axis_overflow[2]=1;}d.light_records[2].area.axis_u=zero_float3();d.light_records[2].area.tan_half_spread=1e-6f;
        d.data.kernel_features|=KERNEL_FEATURE_VOLUME;d.data.integrator.use_direct_light=1;
        bool accepted=true;try{d.validate_lighting(true);}catch(const std::exception &){accepted=false;}
        require(accepted,"Renderer rejected a degenerate area light with a narrow spread and volume direct light");metrics.guards++;
        if(bad==8)continue;
        d.light_records[2].area.len_v=0;d.light_records[2].area.axis_v=zero_float3();reason="degenerate area light with an overflowed and an underflowed axis";}
      // The pinned record of a portal of zero extent (AreaLight::copy_to_kernel: normalize_len of a zero vector, a NaN axis of
      // zero length), a rectangle: accepted with the importance map (background_map_pdf of the NaN direction is NaN, so
      // light_sample's `ls->pdf > 0.0f` rejects the portal's samples: kernel/light/background.h, light.h) and without it (the
      // sample is then valid with a NaN direction, which the closures evaluate); refused by name without the map in a scene
      // with volumes.
      if(bad==10){KernelLight portal=saved[2];portal.area.len_u=0;portal.area.invarea=1.0f;portal.area.axis_u=make_float3(std::numeric_limits<float>::quiet_NaN());d.light_records.push_back(portal);
        d.data.integrator.num_portals=1;d.data.integrator.portal_offset=d.data.integrator.num_lights;d.data.background.portal_weight=1;
        for(float map:{1.0f,0.0f}){d.data.background.map_weight=map;
          bool accepted=true;try{d.validate_lighting(true);}catch(const std::exception &){accepted=false;}
          require(accepted,"Renderer rejected a background light portal with a NaN axis of zero length");metrics.guards++;}
        d.data.kernel_features|=KERNEL_FEATURE_VOLUME;reason="degenerate background light portal";}
      bool rejected=false;try{d.validate_lighting(true);}catch(const std::exception &error){rejected=std::string(error.what()).find(reason)!=std::string::npos;}
      require(rejected,"Emitter guard did not reject case="+std::to_string(bad));metrics.guards++;
    }d.light_records=saved;d.data=saved_data;d.light_axis_overflow=saved_overflow;
#endif
    }
  }
  require(stats.mem_used==0,"Emitter test leaked allocations");std::ofstream(std::string(argv[1])+".library.txt")<<d.gpu.library_path;
  if(exchange_only)std::cout<<"{\"passed\":true,\"sceneExchangeOnly\":\""<<(reference_policy::prepare_only()?"dump":"reference")<<"\",\"cyclesAllocationBytesAfterCleanup\":"<<stats.mem_used<<"}\n";
  else std::cout<<std::setprecision(17)<<"{\"passed\":true,\"samples\":"<<metrics.paths<<",\"guardCases\":"<<metrics.guards<<",\"valid\":"<<metrics.lamp_hits<<",\"sphereHighlightChecks\":"<<metrics.highlights<<",\"sphereInsideHighlightChecks\":"<<metrics.inside_highlights<<",\"defaultSpreadExactChecks\":"<<metrics.default_spread<<",\"otherSpreadChecks\":"<<metrics.other_spread<<",\"numericChecks\":"<<metrics.numeric<<",\"strictDifferences\":"<<metrics.strict<<",\"maximumAbsoluteError\":"<<metrics.maximum<<",\"cyclesAllocationBytesAfterCleanup\":"<<stats.mem_used<<"}\n";
}catch(const std::exception &error){std::cerr<<error.what()<<'\n';status=1;}TaskScheduler::exit();return status;}
