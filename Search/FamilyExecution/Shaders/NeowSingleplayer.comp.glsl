#version 450
#define BONES_K_MODE __RT2_BONES_K_MODE__
#define BONES_HIDDEN_UPGRADES __RT2_BONES_HIDDEN_UPGRADES__
#define BONES_HIDDEN_OFFSET __RT2_BONES_HIDDEN_OFFSET__
#define N_CAPSULE_NICHE_OFFSET __RT2_CAPSULE_NICHE_OFFSET__
#define N_STAGE __RT2_N_STAGE__
#define N_DIRECT_NESTED __RT2_N_DIRECT_NESTED__
#define NR_CAPSULE __RT2_NR_CAPSULE__
#define CAPSULE_PHYSICAL __RT2_CAPSULE_PHYSICAL__
#define N_LEAFY_PRE_GATE __RT2_N_LEAFY_PRE_GATE__
#define N_AUTHORED_UPGRADES __RT2_AUTHORED_UPGRADES__
#define N_LOCAL_RESULTS __RT2_LOCAL_RESULTS__
#define N_TRANSFORM_META_OFFSET __RT2_N_TRANSFORM_META_OFFSET__
#define N_ENTRY_META_OFFSET __RT2_N_ENTRY_META_OFFSET__
#define N_ENTRY_TARGET __RT2_N_ENTRY_TARGET__
#define RT2_N_LEAFY_LAZY 0
#define RT2_PREFIX_HASH_CACHE 0
#define RT2_N_LEAFY_LOCAL_PREFIX 0
#define N_INTERNAL_ORDER 0
#define N_TERMINAL_PAIR 0
#define N_PAIR_MASK 0
#define N_PAIR_ROOT_ONLY 0
#define N_SINGLE_BONES_CHECKPOINT 0
#define N_MODERN_TRANSFORM_GATE 0
#define N_DIRECT_FIRST_DRAW 0
#define N_DENSE_PREFIX_TABLE 0
#define N_LOCAL_SOURCE_MASK -1
#define N_LEAFY_KALEIDOSCOPE_TERMINAL 0
#define N_SMALL_CAPSULE_RARE __RT2_N_SMALL_CAPSULE_RARE__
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
#if RT2_PREFIX_HASH_CACHE && N_STAGE == 0
layout(set=0,binding=13,std430) readonly restrict buffer PrefixHashTable { uint values[]; } prefix_hash_cache;
uint prefix_hash_cache_value(uint i) { return prefix_hash_cache.values[i]; }
#elif RT2_PREFIX_HASH_CACHE && N_DIRECT_FIRST_DRAW
layout(set=0,binding=11,std430) readonly restrict buffer PrefixHashTable { uint values[]; } prefix_hash_cache;
uint prefix_hash_cache_value(uint i) { return prefix_hash_cache.values[i]; }
#elif N_DENSE_PREFIX_TABLE
uint prefix_hash_cache_value(uint i) { return batch.values[8u+i]; }
#endif
uint plan_value(uint i) { return plan_meta.values[i]; }
uint64_t plan_u64(uint i) { return uint64_t(plan_value(i)) | (uint64_t(plan_value(i+1u)) << 32u); }

/*__RT2_NEOW_LOCAL_DONOR__*/
/*__RT2_N_DIRECT_FIRST_DRAW__*/
/*__RT2_NE_SHARED_EVENT__*/
/*__RT2_N_MODERN_TRANSFORM_GATE__*/
/*__RT2_N_INTERNAL_FILTER_ORDER__*/
/*__RT2_N_JOINT_TRANSFORMS__*/
/*__RT2_CAPSULE_COMPOSITE__*/

/*__SECOND_WORD__*/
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
#if N_LOCAL_SOURCE_MASK & ((1 << 3) | (1 << 28))
    if (source == 3u || source == 28u) {
        if (rewards) { next_float(state.rewards); if (source == 3u) next_float(state.rewards); }
        return true;
    }
#endif
#if N_LOCAL_SOURCE_MASK & (1 << 14)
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
#if N_LOCAL_SOURCE_MASK & (1 << 19)
    if (source == 19u && (uses_child_shuffle() ? (streams & 4u) != 0u : niche)) return execute_new_leaf_route(t0,predicate,state);
#endif
#if N_LOCAL_SOURCE_MASK & (1 << 4)
    if (source == 4u && (streams & 4u) != 0u) return execute_leafy_route(count,t0,t1,predicate,state);
#endif
#if N_LOCAL_SOURCE_MASK & (1 << 20)
    if (source == 20u && (streams & 8u) != 0u) return execute_phial_holster_route(count,t0,t1,predicate,state);
#endif
    if (!rewards) return true;
#if N_LOCAL_SOURCE_MASK & (1 << 10)
    if (source == 10u) return execute_arcane_scroll_route(t0,predicate,state);
#endif
#if N_LOCAL_SOURCE_MASK & (1 << 2)
    if (source == 2u) return execute_hefty_tablet_route(t0,predicate,state);
#endif
#if N_LOCAL_SOURCE_MASK & (1 << 15)
    if (source == 15u) return execute_lead_paperweight_route(t0,predicate,state);
#endif
#if N_LOCAL_SOURCE_MASK & (1 << 16)
    if (source == 16u) return execute_lost_coffer_route(count,t0,t1,predicate,state);
#endif
#if N_LOCAL_SOURCE_MASK & (1 << 22)
    if (source == 22u) return execute_scroll_boxes_route(count,t0,t1,t2,flags & 0x7fffffffu,predicate,state);
#endif
    return true;
}
#endif
#if RT2_N_LEAFY_LAZY && N_LEAFY_PRE_GATE
// Independently adapted from shion0528, resource.17 da82f7f:
// https://github.com/shion0528/rollthespire2/blob/da82f7f9023c3d3598d50b8642e93f2801c37ccc/Search/FamilyExecution/Shaders/NeowSingleplayer.comp.glsl
// Only this Boolean gate omits unobserved state; the actual route stays complete.
bool leafy_lazy_pre_gate(uint64_t seed, uint target0, uint target1) {
    uint strike_count = plan_value(58u), defend_count = plan_value(59u);
    if (strike_count == 0u || defend_count == 0u) return false;
    uint64_t mix_state = seed + make_u64(0x7f4a7c15u, 0x9e3779b9u);
    uint64_t initial_s1 = splitmix_next(mix_state);
    uint64_t first = rotl64(initial_s1 * uint64_t(5u), 7u) * uint64_t(9u);
    uint strike = leafy_strike.ids[next_int_current_shortcut_from_mantissa(first >> 11u, strike_count)];
    if (strike != target0 && strike != target1) return false;
    uint64_t second = rt2_second_word(seed, initial_s1);
    uint defend = leafy_defend.ids[next_int_current_shortcut_from_mantissa(second >> 11u, defend_count)];
    return (strike == target0 && defend == target1) || (strike == target1 && defend == target0);
}
#endif
#if N_LEAFY_PRE_GATE || N_TRANSFORM_META_OFFSET >= 0 || N_MODERN_TRANSFORM_GATE
bool leafy_pre_gate(uint64_t root) {
#if N_MODERN_TRANSFORM_GATE
    if (!modern_transform_pre_gate(root)) return false;
#endif
#if N_TRANSFORM_META_OFFSET >= 0
    if(!joint_transform_pre_gate(root))return false;
#endif
#if N_LEAFY_PRE_GATE
    uint o = 4u * 5u;
#if RT2_N_LEAFY_LAZY
    if (conditions.values[o] == 2u)
        return leafy_lazy_pre_gate(root + plan_u64(37u),conditions.values[o+1u],conditions.values[o+2u]);
#endif
    RouteRngState state;
    state.transformations = rng_initialize(root + plan_u64(37u));
    return execute_leafy_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,state);
#else
    return true;
#endif
}
#endif
#if N_LOCAL_RESULTS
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
    bool child_shuffle = uses_child_shuffle();
    bool non_combat_unknown = child_shuffle && advance_a == 0xffffffffu;
#if N_AUTHORED_UPGRADES || N_CAPSULE_NICHE_OFFSET >= 0 || (BONES_HIDDEN_UPGRADES != 0 && BONES_HIDDEN_UPGRADES != 4)
    bool niche_unknown = !child_shuffle && advance_a == 0xffffffffu;
#else
    bool niche_unknown = false;
#endif
    // Keep a single heavy pickup call site through driver compilation. Each
    // iteration still observes the state left by the preceding real pickup.
    uint pickups = b == 255u ? 1u : 2u;
    for (uint pickup = 0u; pickup < pickups; pickup++) {
        bool second = pickup != 0u;
        bool unknown = second && ((non_combat_unknown && (b == 14u || b == 20u)) ||
                                  (niche_unknown && (b == 14u || b == 19u)));
        if (unknown) {
            // Exact owns the dependent identity. K still consumes its fixed Rewards prefix.
            if (b == 14u && (plan_value(82u) & 1u) != 0u)
                for (uint i = 0u; i < 18u; i++) next_u64(state.rewards);
        } else if (!local_operator(second ? b : a, state)) return false;
        if (!second) {
            if (child_shuffle && !non_combat_unknown)
                for (uint i = 0u; i < advance_a; i++) next_u64(state.non_combat);
#if N_AUTHORED_UPGRADES || N_CAPSULE_NICHE_OFFSET >= 0 || (BONES_HIDDEN_UPGRADES != 0 && BONES_HIDDEN_UPGRADES != 4)
            if (!child_shuffle && !niche_unknown)
                for (uint i = 0u; i < advance_a; i++) next_u64(state.niche);
#endif
        }
    }
#if N_AUTHORED_UPGRADES || N_CAPSULE_NICHE_OFFSET >= 0 || (BONES_HIDDEN_UPGRADES != 0 && BONES_HIDDEN_UPGRADES != 4)
    if(!child_shuffle) {
        niche_unknown=niche_unknown || advance_b==0xffffffffu;
        if(!niche_unknown) for(uint i=0u;i<advance_b;i++) next_u64(state.niche);
    }
#endif
    if (plan_value(83u) != 0u) {
        if(niche_unknown || non_combat_unknown || (child_shuffle && advance_b==0xffffffffu)) return true;
        if(child_shuffle)
            for(uint i=0u;i<advance_b;i++) next_u64(state.non_combat);
        uint offset = n1c_meta(12u), count = n1c_meta(13u);
        if (count == 0u) return false;
        uint chosen = uses_child_shuffle() ? next_int(state.non_combat,count) : next_int(state.niche,count);
        return final_curse_matches(other_card_ids.ids[offset+chosen]);
    }
    return true;
}
#if N_CAPSULE_NICHE_OFFSET >= 0
uint capsule_niche_entry(uint source,uint prior) {
    return uint(N_CAPSULE_NICHE_OFFSET)+2u*((source==28u ? 0u : 33u)+(prior==255u ? 32u : prior));
}
uint capsule_niche_count(uint source,uint prior) {
    return source==3u || source==28u ? conditions.values[capsule_niche_entry(source,prior)+1u] : 1u;
}
uint capsule_niche_advance(uint source,uint prior,uint index) {
    if(source!=3u && source!=28u) return 0u;
    return conditions.values[uint(N_CAPSULE_NICHE_OFFSET)+conditions.values[capsule_niche_entry(source,prior)]+index];
}
#endif
// Retained single-value donor for fully authored bounded Capsule physicals.
bool route_authored(uint64_t root,RngState rewards,uint a,uint b) {
    uint da=0u, db=0u;
#if N_AUTHORED_UPGRADES
    da=authored_upgrade_advance(a,255u); db=authored_upgrade_advance(b,a);
    if(da==0xffffffffu || db==0xffffffffu) return true;
#endif
    return route_at_arrival(root,rewards,a,b,da,db);
}
uint capsule_non_combat_mask(uint source) {
    if(source!=3u && source!=28u) return 1u;
    uint mask=plan_value(source==28u ? 0u : 1u);
    if(mask!=0u) return mask;
    if((plan_value(57u)&(1u<<source))!=0u) return 1u;
    return 8u; // Sentinel for unproved pickup consumption.
}
// A complete route shares one advance combination, including its final curse.
bool route(uint64_t root, RngState rewards, uint a, uint b) {
    if (uses_child_shuffle()) {
        bool tail = plan_value(83u) != 0u;
        bool after_a = tail || ((b == 14u || b == 20u) && (conditions.values[b * 5u + 4u] & 0x80000000u) != 0u);
        uint first = after_a ? capsule_non_combat_mask(a) : 1u;
        uint second = tail ? capsule_non_combat_mask(b) : 1u;
        bool combined = tail && ((a == 3u && b == 28u) || (a == 28u && b == 3u)) && plan_value(2u) != 0u;
        if (combined) {
            // Joint Capsule bits are total advances. Bit 3 here is three draws;
            // only the individual pickup masks use bit 3 for unknown advance.
            first = 1u;
            second = plan_value(2u);
        }
        for (uint x = first; x != 0u; x &= x - 1u)
        for (uint y = second; y != 0u; y &= y - 1u) {
            uint da = uint(findLSB(x)), db = uint(findLSB(y));
            if (!combined && da == 3u) da = 0xffffffffu;
            if (!combined && db == 3u) db = 0xffffffffu;
            if (route_at_arrival(root, rewards, a, b, da, db)) return true;
        }
        return false;
    }
#if N_CAPSULE_NICHE_OFFSET >= 0
    bool tail=plan_value(83u)!=0u;
    bool after_a=tail || ((b==14u || b==19u) && (conditions.values[b*5u+4u]&0x80000000u)!=0u);
    uint ca=after_a ? capsule_niche_count(a,255u) : 1u;
    uint cb=tail ? capsule_niche_count(b,a) : 1u;
    for(uint ai=0u;ai<ca;ai++)
    for(uint bi=0u;bi<cb;bi++) {
        uint da=after_a ? capsule_niche_advance(a,255u,ai) : 0u;
        uint db=tail ? capsule_niche_advance(b,a,bi) : 0u;
        if(route_at_arrival(root,rewards,a,b,da,db)) return true;
    }
    return false;
#else
    return route_authored(root,rewards,a,b);
#endif
}

#endif
#if (N_STAGE == 1 || N_STAGE == 3) && N_SINGLE_BONES_CHECKPOINT
bool single_bones_identity(uint64_t root) {
    RngState parent = non_combat_rng(root);
    RngState shuffle_rng = rng_initialize(next_u64(parent));
    uint pos = plan_value(25u);
    for (uint count = plan_value(8u); count > 2u; count--) {
        uint j = next_int(shuffle_rng, count);
        if (j == pos) return false;
        if (pos == count - 1u) pos = j;
    }
    return true;
}
#endif
bool pair_identity(uint64_t root, inout RngState rewards, out uint a, out uint b) {
    bool identity = true;
    a = plan_value(81u); b = 255u;
    bool has_bones = (plan_value(56u) & 2u) != 0u;
    if (has_bones) {
#if N_STAGE == 3 && N_SINGLE_BONES_CHECKPOINT
        if (!single_bones_identity(root)) return false;
#endif
        bool child_shuffle = uses_child_shuffle();
        RngState shuffle_rng = rewards;
        if (child_shuffle) {
            RngState parent = non_combat_rng(root);
            shuffle_rng = rng_initialize(next_u64(parent));
        }
        uint length=plan_value(8u);
        if (plan_value(67u) != 0u) {
            uint p=plan_value(25u), q=plan_value(26u);
#if N_PAIR_MASK
            uint required=(1u<<p)|(1u<<q);
            for (uint count=length; count>2u; count--) {
                uint j=next_int(shuffle_rng,count);
                uint tail=count-1u;
                // The item at j is frozen in the tail. Otherwise move a required
                // tail bit down to j. Future draws never inspect the old tail bit.
                if (((required>>j)&1u)!=0u) return false;
                required|=((required>>tail)&1u)<<j;
#if !N_TERMINAL_PAIR && !N_PAIR_ROOT_ONLY
                if (p==tail) p=j;
#endif
            }
#if N_TERMINAL_PAIR || N_PAIR_ROOT_ONLY
            // Only the unordered set below is observed before appending the ordinal.
            // The private child state and the final two-slot orientation are discarded.
            a=plan_value(27u); b=plan_value(28u);
#else
            // Keep actual offer order in the three-stage checkpoint. On the final
            // swap, the item at the selected slot lands at index 1.
            bool first_at_zero=p!=next_int(shuffle_rng,2u);
            a=plan_value(first_at_zero ? 27u : 28u); b=plan_value(first_at_zero ? 28u : 27u);
#endif
#else
            for (uint count=length;count>1u;count--) {
                uint j=next_int(shuffle_rng,count);
                swap_tracked_position(p,j,count-1u); swap_tracked_position(q,j,count-1u);
                // Fisher-Yates never revisits this tail position. A required
                // relic fixed outside the first two can no longer be offered.
                if (count > 2u && (p == count-1u || q == count-1u)) return false;
            }
            if (p>=2u || q>=2u) return false;
            a=plan_value(p==0u ? 27u : 28u); b=plan_value(p==0u ? 28u : 27u);
#endif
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
}
/*__RT2_BONES_K__*/
#if N_DIRECT_NESTED == 103 && N_LOCAL_RESULTS
bool modern_kaleidoscope_phial_route(RngState rewards, RngState non_combat, bool kaleidoscope_first) {
    RouteRngState state;
    state.rewards = rewards;
    state.non_combat = non_combat;
    const uint k = 14u * 5u, p = 20u * 5u;
    bool check_k = (conditions.values[k+4u] & 0x80000000u) != 0u;
    bool check_phial = (conditions.values[p+4u] & 0x80000000u) != 0u;
    if (!kaleidoscope_first && (check_phial || check_k) &&
        !execute_phial_holster_route(conditions.values[p],conditions.values[p+1u],conditions.values[p+2u],check_phial,state)) return false;

    if (check_k) {
        bool matched = (conditions.values[k+4u] & 4u) != 0u
            ? execute_kaleidoscope_ordered_route(conditions.values[k+1u],conditions.values[k+2u],state)
            : execute_kaleidoscope_route(conditions.values[k],conditions.values[k+1u],conditions.values[k+2u],true,state);
        if (!matched) return false;
    } else if (kaleidoscope_first && check_phial) {
        // Its two child seeds advance the parent independently of Rewards.
        next_u64(state.non_combat);
        next_u64(state.non_combat);
    }
    return !kaleidoscope_first || !check_phial ||
        execute_phial_holster_route(conditions.values[p],conditions.values[p+1u],conditions.values[p+2u],true,state);
}
#endif
/*__RT2_N_MODERN_LOCAL_CAPSULE__*/
bool local_matches(uint64_t root, RngState rewards, uint a, uint b) {
#if N_LEAFY_KALEIDOSCOPE_TERMINAL
    // Stage 0 verified Leafy on the Transformations stream, and stage 1
    // verified the pair. Leafy consumes neither of Kaleidoscope's streams,
    // so both pickup orders present the same Rewards and NonCombat state.
    RouteRngState state;
    state.rewards = rewards;
    state.non_combat = non_combat_rng(root);
    next_u64(state.non_combat); // Bones already forked its shuffle.
    return execute_kaleidoscope_route(1u, conditions.values[14u * 5u + 1u], 0u, true, state);
#else
#if N_SMALL_CAPSULE_RARE
    RngState capsule_rewards = rewards;
    if (next_float(capsule_rewards) < 0.83f) return false;
#endif
#if N_LOCAL_RESULTS
#ifdef RT2_N_MODERN_LOCAL_CAPSULE
    return modern_local_capsule_matches(root,rewards,a,b);
#endif
#if BONES_K_MODE != 0
    return bones_k_matches(root,rewards,a,b);
#endif
#if N_DIRECT_NESTED == 103
    RngState non_combat = non_combat_rng(root);
    next_u64(non_combat); // Bones has already used one parent word to seed its child shuffle.
    if (modern_kaleidoscope_phial_route(rewards,non_combat,a == 14u)) return true;
    return plan_value(12u) == 255u && modern_kaleidoscope_phial_route(rewards,non_combat,b == 14u);
#else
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
    /*__RT2_N_INDEPENDENT_BONES_ORDER__*/
    // Both orders run the same replay from the original RNG state.
    uint orders = (plan_value(56u) & 2u) != 0u && plan_value(12u) == 255u ? 2u : 1u;
    for (uint order = 0u; order < orders; order++) {
        if (route(root, rewards, a, b)) return true;
        uint first = a;
        a = b;
        b = first;
    }
    return false;
#endif
#else
    return true;
#endif
#endif
}
#if N_DIRECT_NESTED == 5 || N_DIRECT_NESTED == 6
bool direct_new_leaf_matches(uint64_t root) {
    RouteRngState state;
    if (uses_child_shuffle()) state.transformations = rng_initialize(root + plan_u64(37u));
    else state.niche = rng_initialize(root + plan_u64(35u));
    return execute_new_leaf_route(conditions.values[19u*5u+1u],true,state);
}
#endif
#if N_DIRECT_NESTED >= 40 && N_DIRECT_NESTED <= 42
RngState direct_phial_rng(uint64_t root) {
    return uses_child_shuffle() ? non_combat_rng(root) : rng_initialize(root + plan_u64(62u));
}
#endif

bool matches(uint64_t root) {
#if N_DIRECT_FIRST_DRAW
    return direct_first_draw_matches(root);
#else
#if NR_CAPSULE == 1 && CAPSULE_PHYSICAL != 0 && CAPSULE_PHYSICAL != 5 && CAPSULE_PHYSICAL != 6
    // Bounded direct-only physical ordering; semantic R matcher is shared.
    RngState capsule_rewards=rng_initialize(root+plan_u64(33u));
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
    RngState lost_prefix=rng_initialize(root+plan_u64(33u));
    uint lost_slot;
    if(!kaleidoscope_rare_prefix(lost_prefix,lost_slot)) return false;
#elif N_DIRECT_NESTED == 13
    RngState lost_potion_prefix=rng_initialize(root+plan_u64(33u));
    for(uint i=0u;i<9u;i++) next_u64(lost_potion_prefix);
    if(next_float(lost_potion_prefix)>0.1f) return false;
#elif N_DIRECT_NESTED == 21
    if(!lead_rare_opportunity(rng_initialize(root+plan_u64(33u)))) return false;
#elif N_DIRECT_NESTED == 30 || N_DIRECT_NESTED == 31
    RouteRngState arcane_state;
    arcane_state.rewards=rng_initialize(root+plan_u64(33u));
    if(!execute_arcane_scroll_route(conditions.values[10u*5u+1u],true,arcane_state)) return false;
#elif N_DIRECT_NESTED == 40
    if(!phial_rare_opportunity(direct_phial_rng(root),conditions.values[20u*5u])) return false;
#endif
#if N_DIRECT_NESTED == 5 || N_DIRECT_NESTED == 6
    if(!direct_new_leaf_matches(root)) return false;
#elif N_DIRECT_NESTED == 7
    RngState special_rewards=rng_initialize(root+plan_u64(33u));
    if(!scroll_special_only(special_rewards)) return false;
#endif
#if N_DIRECT_NESTED >= 1 && N_DIRECT_NESTED <= 3
    RngState prefix_rewards = rng_initialize(root + plan_u64(33u));
    uint prefix_slot;
    if (!kaleidoscope_rare_prefix(prefix_rewards,prefix_slot)) return false;
#if N_DIRECT_NESTED == 3
    // Finish group 0's consumed lanes, then require a Rare opportunity in group 1.
    for(uint i=prefix_slot*3u+1u;i<9u;i++) next_u64(prefix_rewards);
    if (!kaleidoscope_rare_prefix(prefix_rewards,prefix_slot)) return false;
#endif
#endif
#if (N_LEAFY_PRE_GATE || N_TRANSFORM_META_OFFSET >= 0 || N_MODERN_TRANSFORM_GATE) && !defined(RT2_N_INPUT_LEAFY)
    if (!leafy_pre_gate(root)) return false;
#endif
    uint route_mask, curse, curse_ordinal;
    RngState event_rng;
    if (!draw_neow_curse(root,event_rng,curse_ordinal,curse)) return false;
    uint bit = 1u << curse_ordinal;
    if ((plan_value(69u) & bit) != 0u) return false;
    if ((plan_value(68u) & bit) == 0u) {
#if N_ENTRY_META_OFFSET >= 0
        // The P9 gate has resolved curse-only acceptances/rejections. In every
        // remaining single-positive request the tracked identity is mandatory.
        if (!replay_neow_single_required_identity(event_rng,curse,route_mask)) return false;
#else
        if (!replay_neow_top_identity_after_curse(event_rng,curse,route_mask)) return false;
#endif
    }
#if NR_CAPSULE == 1 && CAPSULE_PHYSICAL == 6
    RngState capsule_rewards=rng_initialize(root+plan_u64(33u));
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
    RouteRngState lost_state=initialize_route_rng_state(root,rng_initialize(root+plan_u64(33u)));
    return execute_lost_coffer_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,lost_state);
#endif
#elif N_DIRECT_NESTED >= 20 && N_DIRECT_NESTED <= 22
    RouteRngState lead_state=initialize_route_rng_state(root,rng_initialize(root+plan_u64(33u)));
#if N_DIRECT_NESTED == 20
    if(!lead_rare_opportunity(lead_state.rewards)) return false;
#endif
    return execute_lead_paperweight_route(conditions.values[15u*5u+1u],true,lead_state);
#elif N_DIRECT_NESTED == 30 || N_DIRECT_NESTED == 31
    return true;
#elif N_DIRECT_NESTED == 32 || N_DIRECT_NESTED == 33
    RouteRngState arcane_state;
    arcane_state.rewards=rng_initialize(root+plan_u64(33u));
    return execute_arcane_scroll_route(conditions.values[10u*5u+1u],true,arcane_state);
#elif N_DIRECT_NESTED >= 40 && N_DIRECT_NESTED <= 42
    uint o=20u*5u;
    RngState phial_rng = direct_phial_rng(root);
#if N_DIRECT_NESTED == 41
    if(!phial_rare_opportunity(phial_rng,conditions.values[o])) return false;
#endif
    RouteRngState phial_state;
    if (uses_child_shuffle()) phial_state.non_combat = phial_rng;
    else phial_state.combat_potions = phial_rng;
    return execute_phial_holster_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,phial_state);
#endif
#if N_DIRECT_NESTED == 6 || N_DIRECT_NESTED == 7
    return true; // The complete, sole direct nested predicate already passed.
#elif N_DIRECT_NESTED == 5
    return direct_new_leaf_matches(root);
#elif N_DIRECT_NESTED == 8
    RngState local_special=rng_initialize(root+plan_u64(33u));
    return scroll_special_only(local_special);
#endif
#if N_DIRECT_NESTED == 2
    RouteRngState state = initialize_route_rng_state(root,prefix_rewards);
    uint o=14u*5u;
    return execute_kaleidoscope_body(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,state,prefix_slot,true);
#elif N_DIRECT_NESTED == 1 || N_DIRECT_NESTED == 3 || N_DIRECT_NESTED == 4 || N_DIRECT_NESTED == 9
    // Same concrete direct operator call as the retained-prefix candidate.
    // Keeping the generic source switch here would confound replay versus retention.
    RouteRngState state=initialize_route_rng_state(root,rng_initialize(root+plan_u64(33u)));
    uint o=14u*5u;
    return execute_kaleidoscope_route(conditions.values[o],conditions.values[o+1u],conditions.values[o+2u],true,state);
#endif
    RngState rewards = rng_initialize(root + plan_u64(33u));
    uint a,b;
    return pair_identity(root,rewards,a,b) && local_matches(root,rewards,a,b);
#endif
}
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// Adapted from shion0528, resource.17, da82f7f9023c3d3598d50b8642e93f2801c37ccc.
// https://github.com/shion0528/rollthespire2
void append_ordinal(uint ordinal) {
#if BONES_K_MODE == 1
    ordinal |= bones_k_route_mask << 24u;
#endif
    uint slot=atomicAdd(header.values[2u],1u);
    if(slot<batch.values[5u]) output_ordinals.values[slot]=ordinal;
    else atomicExchange(header.values[3u],1u);
}
void append_after_local(uint ordinal, uint64_t root) {
#ifdef RT2_NE_SHARED_EVENT
    if (!shared_event_matches(root)) return;
#endif
    append_ordinal(ordinal);
}
#if N_STAGE == 4
void main() {
    if (header.values[3u]!=0u) return;
    uint first=gl_GlobalInvocationID.x*8u;
    uint count=min(header.values[6u],batch.values[6u]);
    for(uint lane=0u;lane<8u && first+lane<count;lane++) {
        uint src=(first+lane)*3u;
        uint ordinal=curse_survivors.values[src];
        uint64_t root=make_u64(curse_survivors.values[src+1u],curse_survivors.values[src+2u]);
#ifdef RT2_NE_SHARED_EVENT
        if (!shared_event_matches(root)) continue;
#endif
        if(!internal_final_curse_gate(root)) continue;
        uint slot=atomicAdd(output_ordinals.values[0u],1u);
        if(slot>=batch.values[6u] || slot>=(batch.values[5u]-1u)/3u) {
            atomicExchange(header.values[3u],1u); continue;
        }
        uint dst=1u+slot*3u;
        output_ordinals.values[dst]=ordinal;
        output_ordinals.values[dst+1u]=uint(root);
        output_ordinals.values[dst+2u]=uint(root>>32u);
    }
}
#elif N_STAGE == 1 || N_STAGE == 2
void main() {
    if (header.values[3u]!=0u) return;
    uint first=gl_GlobalInvocationID.x*8u;
#if N_STAGE == 1 && N_INTERNAL_ORDER
    uint count=min(output_ordinals.values[0u],batch.values[6u]);
#else
    uint count=min(header.values[N_STAGE==1 ? 6u : 7u],batch.values[N_STAGE==1 ? 6u : 7u]);
#endif
    for (uint lane=0u;lane<8u && first+lane<count;lane++) {
#if N_STAGE == 1
#if N_INTERNAL_ORDER
        uint src=1u+(first+lane)*3u;
        uint ordinal=output_ordinals.values[src];
        uint64_t root=make_u64(output_ordinals.values[src+1u],output_ordinals.values[src+2u]);
#else
        uint src=(first+lane)*3u;
        uint ordinal=curse_survivors.values[src];
        uint64_t root=make_u64(curse_survivors.values[src+1u],curse_survivors.values[src+2u]);
#endif
#if N_SINGLE_BONES_CHECKPOINT
        if (!single_bones_identity(root)) continue;
#else
        RngState rewards=rng_initialize(root+plan_u64(33u));
        uint a,b;
        if (!pair_identity(root,rewards,a,b)) continue;
#endif
#if N_TERMINAL_PAIR && defined(RT2_NE_SHARED_EVENT)
        if (!shared_event_matches(root)) continue;
#endif
        uint slot=atomicAdd(header.values[7u],1u);
        if(slot>=batch.values[7u]) { atomicExchange(header.values[3u],1u); continue; }
#if N_TERMINAL_PAIR
        // With no remaining local predicate or continuation, the pair is the output.
        append_ordinal(ordinal);
#elif N_SINGLE_BONES_CHECKPOINT
        pair_survivors.values[slot] = first + lane;
#elif N_PAIR_ROOT_ONLY
        // The local predicate needs the root. The child shuffle leaves Rewards untouched.
        uint dst=slot*3u;
        pair_survivors.values[dst]=ordinal;
        pair_survivors.values[dst+1u]=uint(root); pair_survivors.values[dst+2u]=uint(root>>32u);
#else
        uint dst=slot*12u;
        pair_survivors.values[dst]=ordinal;
        pair_survivors.values[dst+1u]=uint(root); pair_survivors.values[dst+2u]=uint(root>>32u);
        pair_survivors.values[dst+3u]=a|(b<<8u);
        pair_survivors.values[dst+4u]=uint(rewards.s0); pair_survivors.values[dst+5u]=uint(rewards.s0>>32u);
        pair_survivors.values[dst+6u]=uint(rewards.s1); pair_survivors.values[dst+7u]=uint(rewards.s1>>32u);
        pair_survivors.values[dst+8u]=uint(rewards.s2); pair_survivors.values[dst+9u]=uint(rewards.s2>>32u);
        pair_survivors.values[dst+10u]=uint(rewards.s3); pair_survivors.values[dst+11u]=uint(rewards.s3>>32u);
#endif
#else
#if N_SINGLE_BONES_CHECKPOINT
        uint src = pair_survivors.values[first + lane] * 3u;
        uint64_t root = make_u64(curse_survivors.values[src + 1u], curse_survivors.values[src + 2u]);
        RngState rewards = rng_initialize(root + plan_u64(33u));
        uint a, b;
        if (pair_identity(root, rewards, a, b) && local_matches(root, rewards, a, b))
            append_after_local(curse_survivors.values[src],root);
#elif N_PAIR_ROOT_ONLY
        uint src=(first+lane)*3u;
        uint64_t root=make_u64(pair_survivors.values[src+1u],pair_survivors.values[src+2u]);
        RngState rewards=rng_initialize(root+plan_u64(33u));
        if(local_matches(root,rewards,plan_value(27u),plan_value(28u))) append_after_local(pair_survivors.values[src],root);
#else
        uint src=(first+lane)*12u;
        uint64_t root=make_u64(pair_survivors.values[src+1u],pair_survivors.values[src+2u]);
        uint pair=pair_survivors.values[src+3u];
        RngState rewards;
        rewards.s0=make_u64(pair_survivors.values[src+4u],pair_survivors.values[src+5u]);
        rewards.s1=make_u64(pair_survivors.values[src+6u],pair_survivors.values[src+7u]);
        rewards.s2=make_u64(pair_survivors.values[src+8u],pair_survivors.values[src+9u]);
        rewards.s3=make_u64(pair_survivors.values[src+10u],pair_survivors.values[src+11u]);
        if(local_matches(root,rewards,pair&255u,pair>>8u)) append_after_local(pair_survivors.values[src],root);
#endif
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
#if (RT2_PREFIX_HASH_CACHE && N_STAGE == 0) || N_DENSE_PREFIX_TABLE
    uint prefix_row, suffix_ordinal;
    uint64_t prefix_hash;
    if(batch.values[4u]==0u && first<count &&
        !prefix_hash_cache_initialize(first,prefix_row,suffix_ordinal,tail,prefix_hash)) {
        atomicExchange(header.values[3u],1u);
        return;
    }
#else
    if (batch.values[4u]==0u && first<count) encode_seed12_packed(base+uint64_t(first),seed_first8,tail);
#endif
#if RT2_N_LEAFY_LOCAL_PREFIX && N_STAGE == 3
    uint64_t local_prefix_hash=uint64_t(0u);
    if(batch.values[4u]==0u && first<count) local_prefix_hash=xxhash64_seed12_prefix(seed_first8);
#endif
#endif
#if N_DENSE_PREFIX_TABLE && N_STAGE == 3 && N_SMALL_CAPSULE_RARE && N_DIRECT_NESTED == 0 && !NR_CAPSULE
#define RT2_N_CACHE_RARE_ROOTS
    // The already-proven rarity prerequisite reads the first Rewards draw.
    // Keep the passing roots together so a warp does fewer long menu shuffles.
    uint pending = 0u;
    uint64_t roots[8];
#endif
    // Donor dispatch accounting: no globally contended atomic per eight roots.
    if (first==0u) header.values[4u]=count;
    for (uint lane=0u;lane<8u && first+lane<count;lane++) {
        uint ordinal=batch.values[4u]==0u ? first+lane : input_ordinals.values[first+lane];
#ifdef RT2_N_INPUT_LEAFY
        uint64_t root;
        if (!rt2_interval_input(base+uint64_t(ordinal),root)) continue;
#elif defined(RT2_MAPPED_SOURCE)
        uint64_t root=rt2_root(base+uint64_t(ordinal));
#else
#if (RT2_PREFIX_HASH_CACHE && N_STAGE == 0) || N_DENSE_PREFIX_TABLE
        uint64_t root=batch.values[4u]==0u ? xxhash64_seed12_from_prefix(prefix_hash,tail) : root_hash_for_ordinal(base+uint64_t(ordinal));
#elif RT2_N_LEAFY_LOCAL_PREFIX && N_STAGE == 3
        uint64_t root=batch.values[4u]==0u ? xxhash64_seed12_from_prefix(local_prefix_hash,tail) : root_hash_for_ordinal(base+uint64_t(ordinal));
#else
        uint64_t root=batch.values[4u]==0u ? xxhash64_seed12_packed(seed_first8,tail) : root_hash_for_ordinal(base+uint64_t(ordinal));
#endif
#endif
#if N_STAGE == 0
        RngState event_rng; uint curse_ordinal,curse;
#if (N_LEAFY_PRE_GATE || N_TRANSFORM_META_OFFSET >= 0 || N_MODERN_TRANSFORM_GATE) && !defined(RT2_N_INPUT_LEAFY)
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
#elif defined(RT2_N_CACHE_RARE_ROOTS)
        roots[lane] = root;
        RngState first_rewards = rng_initialize(root + plan_u64(33u));
        if (next_float(first_rewards) >= 0.83f) pending |= 1u << lane;
#else
#ifdef RT2_NE_SHARED_EVENT
        if (matches(root) && shared_event_matches(root)) append_ordinal(ordinal);
#else
        if (matches(root)) append_ordinal(ordinal);
#endif
#endif
#ifndef RT2_MAPPED_SOURCE
        if(batch.values[4u]==0u && lane<7u) {
#if (RT2_PREFIX_HASH_CACHE && N_STAGE == 0) || N_DENSE_PREFIX_TABLE
            if(first+lane+1u<count && !prefix_hash_cache_advance(prefix_row,suffix_ordinal,tail,prefix_hash)) {
                atomicExchange(header.values[3u],1u);
                return;
            }
#else
#if RT2_N_LEAFY_LOCAL_PREFIX && N_STAGE == 3
            bool prefix_carry=tail==0x5a5a5a5au; // ZZZZ: only this advance changes first8.
#endif
            advance_seed12_packed(seed_first8,tail);
#if RT2_N_LEAFY_LOCAL_PREFIX && N_STAGE == 3
            if(prefix_carry) local_prefix_hash=xxhash64_seed12_prefix(seed_first8);
#endif
#endif
        }
#endif
    }
#ifdef RT2_N_CACHE_RARE_ROOTS
    while (pending != 0u) {
        uint lane = uint(findLSB(pending));
        pending &= pending - 1u;
        if (matches(roots[lane])) append_ordinal(first + lane);
    }
#endif
}
#endif
