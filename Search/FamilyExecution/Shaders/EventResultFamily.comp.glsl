#version 450
#extension GL_EXT_shader_explicit_arithmetic_types_int64 : require
#extension GL_EXT_shader_explicit_arithmetic_types_float64 : require
layout(local_size_x=64) in;
const uint INVALID_ID=65535u, SEED_LENGTH=12u, RADIX=34u;
layout(set=0,binding=0,std430) readonly buffer Batch {uint v[];} batch;
layout(set=0,binding=1,std430) readonly buffer Plan {uint values[];} event_plan_buffer;
layout(set=0,binding=2,std430) readonly buffer Colors {uint ids[];} colorful_pool_buffer;
layout(set=0,binding=3,std430) readonly buffer Input {uint v[];} input_ids;
layout(set=0,binding=4,std430) buffer Header {uint v[];} header;
layout(set=0,binding=5,std430) buffer Output {uint v[];} output_ids;
layout(set=0,binding=6,std430) readonly buffer SeedPrefix {uint v[];} seed_prefix;
/*__RNG__*/
/*__SECOND_WORD__*/
/*__E_PREDICATE__*/
uint prefix_hash_cache_value(uint index) { return seed_prefix.v[index]; }
/*__RT2_ORDINAL_PREFIX_LOOKUP__*/

bool load_event_root(uint ordinal, out uint64_t root) {
#ifdef RT2_MAPPED_SOURCE
    root = rt2_root(make_u64(batch.v[0],batch.v[1])+uint64_t(ordinal));
    return true;
#endif
    if (batch.v[7] == 0u) {
        root = root_hash_for_ordinal(make_u64(batch.v[0], batch.v[1]) + uint64_t(ordinal));
        return true;
    }
    uint row, suffix, tail4;
    uint64_t prefix;
    if (!prefix_hash_cache_initialize(ordinal, row, suffix, tail4, prefix)) {
        atomicOr(header.v[3], 4u);
        return false;
    }
    uint64_t hash = prefix ^ (uint64_t(tail4) * prime1());
    hash = rotl64(hash, 23u) * prime2() + prime3();
    hash ^= hash >> 33u;
    hash *= prime2();
    hash ^= hash >> 29u;
    hash *= prime3();
    root = hash ^ (hash >> 32u);
    return true;
}
void main(){
 uint i=gl_GlobalInvocationID.x;if(i>=batch.v[3])return;
 if(gl_LocalInvocationIndex==0u)atomicAdd(header.v[4],min(64u,batch.v[3]-i));
 uint ordinal=batch.v[4]==0u?batch.v[6]+i:input_ids.v[i];
 if(ordinal>=batch.v[2]){atomicOr(header.v[3],1u);return;}
#ifdef RT2_MATCH_ORDINAL
 bool matched = rt2_match_ordinal(make_u64(batch.v[0],batch.v[1]) + uint64_t(ordinal));
#else
 uint64_t root;
 bool matched = load_event_root(ordinal,root) && event_candidate(root);
#endif
 if(matched){
  uint p=atomicAdd(header.v[2],1u);
  if(p>=batch.v[5]){atomicOr(header.v[3],2u);return;}output_ids.v[p]=ordinal;
 }
}
