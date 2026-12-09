// Each draw may land in the target's exact interval only inside its padded
// high-word range. Count every possible hit, including uncertain boundaries.
bool may_supply_prefix(uint64_t root) {
    const uint at = PREFIX_META;
    rng_initialize(root + make_u64(plan.v[at], plan.v[at + 1u]));
    uint possible = 0u;
    for (uint i = 0u; i < PREFIX_DRAWS; i++) {
        uint approx = uint(s1 >> 32u) * 5760u;
        possible += uint(approx - plan.v[at + 2u] < plan.v[at + 3u]/*__RT2_T_EXTRA_RANK_RANGE__*/);
        next_u64();
    }
    return possible >= PREFIX_MINIMUM;
}
