// Each draw may land in the target's exact interval only inside its padded
// high-word range. Count every possible hit, including uncertain boundaries.
bool may_supply_prefix(uint64_t root) {
    const uint at = PREFIX_META;
#ifdef N_TRANSFORM_COUNT_PREFIX
    RngState prefix_rng = rng_initialize(root + make_u64(plan.v[at], plan.v[at + 1u]));
#define PREFIX_S1 prefix_rng.s1
#define PREFIX_ADVANCE next_u64(prefix_rng)
#else
    rng_initialize(root + make_u64(plan.v[at], plan.v[at + 1u]));
#define PREFIX_S1 s1
#define PREFIX_ADVANCE next_u64()
#endif
    for (uint i = 0u; i < PREFIX_SKIP; i++) PREFIX_ADVANCE;
    uint possible = 0u;
    for (uint i = 0u; i < PREFIX_DRAWS; i++) {
        uint approx = uint(PREFIX_S1 >> 32u) * 5760u;
#ifdef PREFIX_MASK
        uint bucket = approx >> 22u;
        uint bits = plan.v[at + 2u + (bucket >> 5u)];
        possible += (bits >> (bucket & 31u)) & 1u;
#else
        possible += uint(approx - plan.v[at + 2u] < plan.v[at + 3u]/*__RT2_T_EXTRA_RANK_RANGE__*/);
#endif
#ifdef N_TRANSFORM_COUNT_PREFIX
        // One checkpoint after two hits become necessary. Even granting
        // every remaining draw cannot rescue a root below that count.
        if (i + 1u == PREFIX_DRAWS - PREFIX_MINIMUM + 2u && possible < 2u) return false;
#endif
        PREFIX_ADVANCE;
    }
#undef PREFIX_ADVANCE
#undef PREFIX_S1
    return possible >= PREFIX_MINIMUM;
}
