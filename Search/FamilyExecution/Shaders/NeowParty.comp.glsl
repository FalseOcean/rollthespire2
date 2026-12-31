#version 450
/*__PARTY_FIXED_PICKUP__*/
#ifdef PARTY_FIXED_PICKUP
#define PARTY_SOURCE(id) ((id) == PARTY_FIXED_PICKUP)
#else
#define PARTY_SOURCE(id) 1
#endif
#define N_PARTY_DIRECT_DRAW 0
#define N_DENSE_PREFIX_TABLE 0
#define BONES_K_MODE __RT2_BONES_K_MODE__
#define N_STAGE __RT2_N_STAGE__
#define N_DIRECT_NESTED __RT2_N_DIRECT_NESTED__
#define NR_CAPSULE __RT2_NR_CAPSULE__
#define CAPSULE_PHYSICAL __RT2_CAPSULE_PHYSICAL__
#define N_LEAFY_PRE_GATE __RT2_N_LEAFY_PRE_GATE__
#define N_AUTHORED_UPGRADES __RT2_AUTHORED_UPGRADES__
#define N_LOCAL_RESULTS __RT2_LOCAL_RESULTS__
#extension GL_EXT_shader_explicit_arithmetic_types_int64 : require
#extension GL_EXT_shader_explicit_arithmetic_types_float64 : require
layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;
layout(set=0,binding=0,std430) readonly restrict buffer Batch { uint values[]; } batch;
layout(set=0,binding=1,std430) readonly restrict buffer Meta { uint values[]; } plan_meta;
layout(set=0,binding=2,std430) readonly restrict buffer Pools { uint values[]; } other_pool_meta;
layout(set=0,binding=3,std430) readonly restrict buffer Cards { uint ids[]; } other_card_ids;
layout(set=0,binding=4,std430) readonly restrict buffer Strike { uint ids[]; } leafy_strike;
layout(set=0,binding=5,std430) readonly restrict buffer Defend { uint ids[]; } leafy_defend;
layout(set=0,binding=6,std430) restrict buffer Header { uint values[]; } header;
layout(set=0,binding=7,std430) restrict buffer Output { uint values[]; } output_ordinals;
layout(set=0,binding=8,std430) readonly restrict buffer Bones { uint values[]; } bones;
layout(set=0,binding=9,std430) readonly restrict buffer Conditions { uint values[]; } conditions;
layout(set=0,binding=10,std430) readonly restrict buffer Input { uint values[]; } input_ordinals;
#if N_STAGE != 3
layout(set=0,binding=11,std430) restrict buffer CurseSurvivors { uint values[]; } curse_survivors;
layout(set=0,binding=12,std430) restrict buffer PairSurvivors { uint values[]; } pair_survivors;
#endif
uint plan_value(uint i) { return plan_meta.values[i]; }
uint64_t plan_u64(uint i) { return uint64_t(plan_value(i)) | (uint64_t(plan_value(i+1u)) << 32u); }
uint n_arrival=0u;
/*__RT2_NEOW_LOCAL_DONOR__*/
#if N_DENSE_PREFIX_TABLE
uint prefix_hash_cache_value(uint i) { return batch.values[8u+i]; }
/*__RT2_N_PREFIX_TABLE_HELPERS__*/
#endif
/*__RT2_PARTY_DIRECT_DRAW__*/
/*__RT2_CAPSULE_COMPOSITE__*/

#if N_DIRECT_NESTED == 101
bool bones_kaleidoscope_rarity_gate(RngState arrival, uint targets) {
    uint slot;
    bool first = kaleidoscope_rare_prefix(arrival,slot);
    if (targets==1u && first) return true;
    if (targets==2u && !first) return false;
    // Finish the first group's nine Rewards calls in a COPY of route arrival.
    // A failed prefix consumed seven calls; a hit consumed 3*slot+1.
    uint consumed=first ? slot*3u+1u : 7u;
    for(uint i=consumed;i<9u;i++) next_u64(arrival);
    return kaleidoscope_rare_prefix(arrival,slot);
}
#endif

#if N_LOCAL_RESULTS
bool local_operator(uint source, inout RouteRngState state) {
    if (source == 255u) return true;
    uint o = source * 5u;
    uint count = conditions.values[o], t0 = conditions.values[o+1u], t1 = conditions.values[o+2u], t2 = conditions.values[o+3u];
    uint flags = conditions.values[o+4u];
    bool predicate = (flags & 0x80000000u) != 0u;
    uint streams = plan_value(82u);
    bool rewards = (streams & 1u) != 0u, niche = (streams & 2u) != 0u;
#if PARTY_SOURCE(3) || PARTY_SOURCE(28)
    if (source == 3u || source == 28u) {
        if (rewards) { next_float(state.rewards); if (source == 3u) next_float(state.rewards); }
        return true;
    }
#endif
#if PARTY_SOURCE(14)
    if (source == 14u) {
#if N_DIRECT_NESTED == 101
        if(predicate && !bones_kaleidoscope_rarity_gate(state.rewards,count)) return false;
#endif
        if (rewards) return predicate && (flags & 4u) != 0u
            ? execute_kaleidoscope_ordered_route(t0,t1,state)
            : execute_kaleidoscope_route(count,t0,t1,predicate,state);
        if (niche) { shuffled_opening_pool_order(plan_value(9u),state); shuffled_opening_pool_order(plan_value(9u),state); }
    }
#endif
#if PARTY_SOURCE(19)
    if (source == 19u && (uses_child_shuffle() ? (streams & 4u) != 0u : niche)) return execute_new_leaf_route(t0,predicate,state);
#endif
#if PARTY_SOURCE(4)
    if (source == 4u && (streams & 4u) != 0u) return execute_leafy_route(count,t0,t1,predicate,state);
#endif
#if PARTY_SOURCE(20)
    if (source == 20u && (streams & 8u) != 0u) return execute_phial_holster_route(count,t0,t1,predicate,state);
#endif
    if (!rewards) return true;
#if PARTY_SOURCE(17)
    if (source == 17u) return execute_massive_scroll_route(t0,predicate,state);
#endif
#if PARTY_SOURCE(10)
    if (source == 10u) return execute_arcane_scroll_route(t0,predicate,state);
#endif
#if PARTY_SOURCE(2)
    if (source == 2u) return execute_hefty_tablet_route(t0,predicate,state);
#endif
#if PARTY_SOURCE(15)
    if (source == 15u) return execute_lead_paperweight_route(t0,predicate,state);
#endif
#if PARTY_SOURCE(16)
    if (source == 16u) return execute_lost_coffer_route(count,t0,t1,predicate,state);
#endif
#if PARTY_SOURCE(22)
    if (source == 22u) return execute_scroll_boxes_route(count,t0,t1,t2,flags & 0x7fffffffu,predicate,state);
#endif
    return true;
}
#if N_LEAFY_PRE_GATE
bool leafy_pre_gate(uint64_t root) {
    uint o = 4u * 5u;
    RouteRngState state;
    state.transformations = rng_initialize(root + uint64_t(plan_value(5u)) + plan_u64(37u));
    return execute_leafy_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,state);
}
#endif
#if N_AUTHORED_UPGRADES
uint authored_upgrade_advance(uint source, uint prior) {
    if(source!=3u && source!=28u) return 0u;
    return conditions.values[160u+(source==28u ? 0u : 33u)+(prior==255u ? 32u : prior)];
}
#endif
bool route_at_arrival(uint64_t root, RngState rewards, uint a, uint b, uint advance_a, uint advance_b) {
#if NR_CAPSULE == 1
    return capsule_composite(a,rewards,root);
#endif
    for (uint i=0u; i<plan_value(84u); i++) {
        uint source=plan_value(85u+i);
        if (source != a && source != b) return false;
    }
    RouteRngState state = initialize_route_rng_state(root,rewards);
    if (!local_operator(a,state)) return false;
#if N_AUTHORED_UPGRADES
    for(uint i=0u;i<advance_a;i++) next_u64(state.niche);
#endif
    bool child_shuffle = uses_child_shuffle();
    uint neutral_capsules = plan_value(57u);
    bool non_combat_unknown = child_shuffle && (a==3u || a==28u) && (neutral_capsules & (1u << a)) == 0u;
    if (!(non_combat_unknown && (b==14u || b==20u)) && !local_operator(b,state)) return false;
#if N_AUTHORED_UPGRADES
    for(uint i=0u;i<advance_b;i++) next_u64(state.niche);
#endif
    if (plan_value(83u) != 0u) {
        if (non_combat_unknown ||
            (child_shuffle && (b==3u || b==28u) && (neutral_capsules & (1u << b)) == 0u)) return true;
        uint offset = n1c_meta(12u), count = n1c_meta(13u);
        if (count == 0u) return false;
        uint chosen = uses_child_shuffle() ? next_int(state.non_combat,count) : next_int(state.niche,count);
        return final_curse_matches(other_card_ids.ids[offset+chosen]);
    }
    return true;
}
// Fixed player ownership; enumerate only the possible shared-state arrivals.
bool route(uint64_t root, RngState rewards, uint a, uint b) {
    uint prefix=85u+plan_value(84u), da=0u, db=0u;
#if N_AUTHORED_UPGRADES
    da=authored_upgrade_advance(a,255u); db=authored_upgrade_advance(b,a);
#endif
    uint bound=plan_value(prefix+3u);
    if((da==0xffffffffu||db==0xffffffffu)&&bound==0xffffffffu)return true;
    uint min_a=da==0xffffffffu?0u:da, max_a=da==0xffffffffu?bound:da;
    uint min_b=db==0xffffffffu?0u:db, max_b=db==0xffffffffu?bound:db;
    for(n_arrival=0u;n_arrival<max(1u,plan_value(prefix+2u));++n_arrival)
    for(uint x=min_a;x<=max_a;++x)for(uint y=min_b;y<=max_b;++y)
        if(route_at_arrival(root,rewards,a,b,x,y))return true;
    return false;
}

#endif
bool pair_identity(uint64_t root, inout RngState rewards, out uint a, out uint b) {
    a = plan_value(81u); b = 255u;
#ifdef PARTY_FIXED_PICKUP
    return true;
#else
    bool identity = true;
    bool has_bones = (plan_value(56u) & 2u) != 0u;
    if (has_bones) {
        bool child_shuffle = uses_child_shuffle();
        RngState shuffle_rng = rewards;
        if (child_shuffle) {
            RngState parent = non_combat_rng(root);
            shuffle_rng = rng_initialize(next_u64(parent));
        }
        uint length=plan_value(8u);
        if (plan_value(67u) != 0u) {
            uint p=plan_value(25u), q=plan_value(26u);
            for (uint count=length;count>1u;count--) {
                uint j=next_int(shuffle_rng,count);
                swap_tracked_position(p,j,count-1u); swap_tracked_position(q,j,count-1u);
            }
            if (p>=2u || q>=2u) return false;
            a=plan_value(p==0u ? 27u : 28u); b=plan_value(p==0u ? 28u : 27u);
        } else {
            uint pool[64];
            for (uint i=0u;i<length;i++) pool[i]=bones.values[i];
            for (uint count=length;count>1u;count--) {
                uint j=next_int(shuffle_rng,count); uint temp=pool[j]; pool[j]=pool[count-1u]; pool[count-1u]=temp;
            }
            a=pool[0]; b=pool[1];
        }
        if (!child_shuffle) rewards = shuffle_rng;
        uint64_t pair=relic_bit(a)|relic_bit(b), any=plan_u64(48u), all=plan_u64(50u), ban=plan_u64(52u);
        identity = identity && (any==uint64_t(0u)||(pair&any)!=uint64_t(0u)) && (pair&all)==all && (pair&ban)==uint64_t(0u);
        if (plan_value(12u)!=255u && plan_value(13u)!=255u) {
            identity = identity && pair==(relic_bit(plan_value(12u))|relic_bit(plan_value(13u)));
            a=plan_value(12u); b=plan_value(13u);
        }
    }
    return identity;
#endif
}
/*__RT2_BONES_K__*/
bool local_matches(uint64_t root, RngState rewards, uint a, uint b) {
#if N_LOCAL_RESULTS
#if BONES_K_MODE != 0
    return bones_k_matches(root,rewards,a,b);
#endif
#if N_DIRECT_NESTED == 102
    // Fixed K + Phial only, no Final Curse or other stateful pickup. K consumes
    // Rewards/Niche; Phial consumes CombatPotionGeneration. Both pickup orders
    // therefore observe the same product outputs. Reuse both canonical bodies.
    RouteRngState state=initialize_route_rng_state(root,rewards);
    uint k=14u*5u,p=20u*5u;
    if((conditions.values[k+4u]&0x80000000u)!=0u &&
        !execute_kaleidoscope_route(conditions.values[k],conditions.values[k+1u],conditions.values[k+2u],true,state)) return false;
    if((conditions.values[p+4u]&0x80000000u)!=0u &&
        !execute_phial_holster_route(conditions.values[p],conditions.values[p+1u],conditions.values[p+2u],true,state)) return false;
    return true;
#endif
#if NR_CAPSULE == 2
    return bones_capsule_composite(a,b,rewards,root);
#endif
    if (NR_CAPSULE==0 && plan_value(84u)==0u && plan_value(83u)==0u) return true;
#ifdef PARTY_FIXED_PICKUP
    return route(root,rewards,uint(PARTY_FIXED_PICKUP),255u);
#else
    bool forward=route(root,rewards,a,b);
#if N_DIRECT_NESTED == 100 || N_DIRECT_NESTED == 101
    if(forward) return true;
#endif
    if ((plan_value(56u) & 2u)==0u || plan_value(12u)!=255u) return forward;
    bool reverse=route(root,rewards,b,a);
    return forward || reverse;
#endif
#else
    return true;
#endif
}
bool matches(uint64_t root) {
#if NR_CAPSULE == 1 && CAPSULE_PHYSICAL != 0 && CAPSULE_PHYSICAL != 5 && CAPSULE_PHYSICAL != 6
    // Bounded direct-only physical ordering; semantic R matcher is shared.
    RngState capsule_rewards=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
#if CAPSULE_PHYSICAL == 1
    return capsule_composite(plan_value(81u),capsule_rewards,root);
#elif CAPSULE_PHYSICAL == 2 || CAPSULE_PHYSICAL == 3 || CAPSULE_PHYSICAL == 4
    uint capsule_rarity0,capsule_rarity1;
    if(!capsule_rarity_projection(plan_value(81u),capsule_rewards,capsule_rarity0,capsule_rarity1)) return false;
#if CAPSULE_PHYSICAL == 4
    return true; // Rarity-only private stage/diagnostic, never a complete NR invocation.
#endif
#endif
#endif
#if N_DIRECT_NESTED == 11 || N_DIRECT_NESTED == 12
    RngState lost_prefix=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
    uint lost_slot;
    if(!kaleidoscope_rare_prefix(lost_prefix,lost_slot)) return false;
#elif N_DIRECT_NESTED == 13
    RngState lost_potion_prefix=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
    for(uint i=0u;i<9u;i++) next_u64(lost_potion_prefix);
    if(next_float(lost_potion_prefix)>0.1f) return false;
#elif N_DIRECT_NESTED == 21
    if(!lead_rare_opportunity(rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u)))) return false;
#elif N_DIRECT_NESTED == 30 || N_DIRECT_NESTED == 31
    RouteRngState arcane_state;
    arcane_state.rewards=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
    if(!execute_arcane_scroll_route(conditions.values[10u*5u+1u],true,arcane_state)) return false;
#elif N_DIRECT_NESTED == 40
    if(!phial_rare_opportunity(rng_initialize(root+plan_u64(62u)),conditions.values[20u*5u])) return false;
#endif
#if N_DIRECT_NESTED == 5 || N_DIRECT_NESTED == 6
    RouteRngState new_leaf_state;
    new_leaf_state.niche=rng_initialize(root+plan_u64(35u));
    if(!execute_new_leaf_route(conditions.values[19u*5u+1u],true,new_leaf_state)) return false;
#elif N_DIRECT_NESTED == 7
    RngState special_rewards=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
    if(!scroll_special_only(special_rewards)) return false;
#endif
#if N_DIRECT_NESTED >= 1 && N_DIRECT_NESTED <= 3
    RngState prefix_rewards = rng_initialize(root + uint64_t(plan_value(5u)) + plan_u64(33u));
    uint prefix_slot;
    if (!kaleidoscope_rare_prefix(prefix_rewards,prefix_slot)) return false;
#if N_DIRECT_NESTED == 3
    // Finish group 0's consumed lanes, then require a Rare opportunity in group 1.
    for(uint i=prefix_slot*3u+1u;i<9u;i++) next_u64(prefix_rewards);
    if (!kaleidoscope_rare_prefix(prefix_rewards,prefix_slot)) return false;
#endif
#endif
#if N_LEAFY_PRE_GATE
    if (!leafy_pre_gate(root)) return false;
#endif
    uint route_mask, curse, curse_ordinal;
    RngState event_rng;
    if (!draw_neow_curse(root,event_rng,curse_ordinal,curse)) return false;
    uint bit = 1u << curse_ordinal;
    if ((plan_value(69u) & bit) != 0u) return false;
    if ((plan_value(68u) & bit) == 0u && !replay_neow_top_identity_after_curse(event_rng,curse,route_mask)) return false;
#if NR_CAPSULE == 1 && CAPSULE_PHYSICAL == 6
    RngState capsule_rewards=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
    uint post_entry_rarity0,post_entry_rarity1;
    return capsule_rarity_projection(plan_value(81u),capsule_rewards,post_entry_rarity0,post_entry_rarity1);
#endif
#if NR_CAPSULE == 1 && (CAPSULE_PHYSICAL == 2 || CAPSULE_PHYSICAL == 5)
    return true; // Bounded Entry completed; target projection follows in private R.
#endif
#if N_DIRECT_NESTED >= 10 && N_DIRECT_NESTED <= 14
    uint o=16u*5u;
#if N_DIRECT_NESTED == 12
    RouteRngState lost_state=initialize_route_rng_state(root,lost_prefix);
    return execute_lost_coffer_body(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,lost_state,lost_slot,true);
#else
    RouteRngState lost_state=initialize_route_rng_state(root,rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u)));
    return execute_lost_coffer_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,lost_state);
#endif
#elif N_DIRECT_NESTED >= 20 && N_DIRECT_NESTED <= 22
    RouteRngState lead_state=initialize_route_rng_state(root,rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u)));
#if N_DIRECT_NESTED == 20
    if(!lead_rare_opportunity(lead_state.rewards)) return false;
#endif
    return execute_lead_paperweight_route(conditions.values[15u*5u+1u],true,lead_state);
#elif N_DIRECT_NESTED == 30 || N_DIRECT_NESTED == 31
    return true;
#elif N_DIRECT_NESTED == 32 || N_DIRECT_NESTED == 33
    RouteRngState arcane_state;
    arcane_state.rewards=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
    return execute_arcane_scroll_route(conditions.values[10u*5u+1u],true,arcane_state);
#elif N_DIRECT_NESTED >= 40 && N_DIRECT_NESTED <= 42
    RouteRngState phial_state;
    phial_state.combat_potions=rng_initialize(root+plan_u64(62u));
    uint o=20u*5u;
#if N_DIRECT_NESTED == 41
    if(!phial_rare_opportunity(phial_state.combat_potions,conditions.values[o])) return false;
#endif
    return execute_phial_holster_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,phial_state);
#endif
#if N_DIRECT_NESTED == 6 || N_DIRECT_NESTED == 7
    return true; // The complete, sole direct nested predicate already passed.
#elif N_DIRECT_NESTED == 5
    RouteRngState replay_leaf;
    replay_leaf.niche=rng_initialize(root+plan_u64(35u));
    return execute_new_leaf_route(conditions.values[19u*5u+1u],true,replay_leaf);
#elif N_DIRECT_NESTED == 8
    RngState local_special=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
    return scroll_special_only(local_special);
#endif
#if N_DIRECT_NESTED == 2
    RouteRngState state = initialize_route_rng_state(root,prefix_rewards);
    uint o=14u*5u;
    return execute_kaleidoscope_body(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,state,prefix_slot,true);
#elif N_DIRECT_NESTED == 1 || N_DIRECT_NESTED == 3 || N_DIRECT_NESTED == 4 || N_DIRECT_NESTED == 9
    // Same concrete direct operator call as the retained-prefix candidate.
    // Keeping the generic source switch here would confound replay versus retention.
    RouteRngState state=initialize_route_rng_state(root,rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u)));
    uint o=14u*5u;
    return execute_kaleidoscope_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,state);
#endif
    RngState rewards = rng_initialize(root + uint64_t(plan_value(5u)) + plan_u64(33u));
    uint a,b;
    return pair_identity(root,rewards,a,b) && local_matches(root,rewards,a,b);
}
void append_ordinal(uint ordinal) {
#if BONES_K_MODE == 1
    ordinal |= bones_k_route_mask << 24u;
#endif
    uint slot=atomicAdd(header.values[2u],1u);
    if(slot<batch.values[5u]) output_ordinals.values[slot]=ordinal;
    else atomicExchange(header.values[3u],1u);
}
#if N_STAGE == 1 || N_STAGE == 2
void main() {
    if (header.values[3u]!=0u) return;
    uint first=gl_GlobalInvocationID.x*8u;
    uint count=min(header.values[N_STAGE==1 ? 6u : 7u],batch.values[N_STAGE==1 ? 6u : 7u]);
    for (uint lane=0u;lane<8u && first+lane<count;lane++) {
#if N_STAGE == 1
        uint src=(first+lane)*3u;
        uint ordinal=curse_survivors.values[src];
        uint64_t root=make_u64(curse_survivors.values[src+1u],curse_survivors.values[src+2u]);
        RngState rewards=rng_initialize(root+uint64_t(plan_value(5u))+plan_u64(33u));
        uint a,b;
        if (!pair_identity(root,rewards,a,b)) continue;
        uint slot=atomicAdd(header.values[7u],1u);
        if(slot>=batch.values[7u]) { atomicExchange(header.values[3u],1u); continue; }
        uint dst=slot*12u;
        pair_survivors.values[dst]=ordinal;
        pair_survivors.values[dst+1u]=uint(root); pair_survivors.values[dst+2u]=uint(root>>32u);
        pair_survivors.values[dst+3u]=a|(b<<8u);
        pair_survivors.values[dst+4u]=uint(rewards.s0); pair_survivors.values[dst+5u]=uint(rewards.s0>>32u);
        pair_survivors.values[dst+6u]=uint(rewards.s1); pair_survivors.values[dst+7u]=uint(rewards.s1>>32u);
        pair_survivors.values[dst+8u]=uint(rewards.s2); pair_survivors.values[dst+9u]=uint(rewards.s2>>32u);
        pair_survivors.values[dst+10u]=uint(rewards.s3); pair_survivors.values[dst+11u]=uint(rewards.s3>>32u);
#else
        uint src=(first+lane)*12u;
        uint64_t root=make_u64(pair_survivors.values[src+1u],pair_survivors.values[src+2u]);
        uint pair=pair_survivors.values[src+3u];
        RngState rewards;
        rewards.s0=make_u64(pair_survivors.values[src+4u],pair_survivors.values[src+5u]);
        rewards.s1=make_u64(pair_survivors.values[src+6u],pair_survivors.values[src+7u]);
        rewards.s2=make_u64(pair_survivors.values[src+8u],pair_survivors.values[src+9u]);
        rewards.s3=make_u64(pair_survivors.values[src+10u],pair_survivors.values[src+11u]);
        if(local_matches(root,rewards,pair&255u,pair>>8u)) append_ordinal(pair_survivors.values[src]);
#endif
    }
}
#else
void main() {
    uint first=gl_GlobalInvocationID.x*8u;
    uint count=batch.values[3u];
    uint64_t base=uint64_t(batch.values[0u])|(uint64_t(batch.values[1u])<<32u);
#ifndef RT2_MAPPED_SOURCE
    uint64_t seed_first8; uint tail;
#if N_DENSE_PREFIX_TABLE
    uint prefix_row, suffix_ordinal;
    uint64_t prefix_hash;
    if (first<count && !prefix_hash_cache_initialize(first,prefix_row,suffix_ordinal,tail,prefix_hash)) {
        atomicExchange(header.values[3u],1u);
        return;
    }
#else
    if (batch.values[4u]==0u && first<count) encode_seed12_packed(base+uint64_t(first),seed_first8,tail);
#if N_PARTY_DIRECT_DRAW
    uint64_t prefix_hash = uint64_t(0u);
    if (batch.values[4u]==0u && first<count) prefix_hash = party_seed12_prefix(seed_first8);
#endif
#endif
#endif
    // Donor dispatch accounting: no globally contended atomic per eight roots.
    if (first==0u) header.values[4u]=count;
    for (uint lane=0u;lane<8u && first+lane<count;lane++) {
        uint ordinal=batch.values[4u]==0u ? first+lane : input_ordinals.values[first+lane];
#ifdef RT2_MAPPED_SOURCE
        uint64_t root=rt2_root(base+uint64_t(ordinal));
#else
#if N_DENSE_PREFIX_TABLE
        uint64_t root=party_seed12_tail(prefix_hash,tail);
#elif N_PARTY_DIRECT_DRAW
        uint64_t root=batch.values[4u]==0u ? party_seed12_tail(prefix_hash,tail) : root_hash_for_ordinal(base+uint64_t(ordinal));
#else
        uint64_t root=batch.values[4u]==0u ? xxhash64_seed12_packed(seed_first8,tail) : root_hash_for_ordinal(base+uint64_t(ordinal));
#endif
#endif
#if N_STAGE == 0
        RngState event_rng; uint curse_ordinal,curse;
#if N_LEAFY_PRE_GATE
        if (leafy_pre_gate(root) && draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u) {
#else
        if (draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u) {
#endif
            uint slot=atomicAdd(header.values[6u],1u);
            if(slot<batch.values[6u]) {
                uint dst=slot*3u;
                curse_survivors.values[dst]=ordinal;
                curse_survivors.values[dst+1u]=uint(root); curse_survivors.values[dst+2u]=uint(root>>32u);
            } else atomicExchange(header.values[3u],1u);
        }
#else
        if (matches(root)) append_ordinal(ordinal);
#endif
#ifndef RT2_MAPPED_SOURCE
#if N_DENSE_PREFIX_TABLE
        if (lane<7u && first+lane+1u<count && !prefix_hash_cache_advance(prefix_row,suffix_ordinal,tail,prefix_hash)) {
            atomicExchange(header.values[3u],1u);
            return;
        }
#else
        if(batch.values[4u]==0u && lane<7u) {
#if N_PARTY_DIRECT_DRAW
            bool carry = tail == 0x5a5a5a5au;
#endif
            advance_seed12_packed(seed_first8,tail);
#if N_PARTY_DIRECT_DRAW
            if (carry) prefix_hash = party_seed12_prefix(seed_first8);
#endif
        }
#endif
#endif
    }
}
#endif
