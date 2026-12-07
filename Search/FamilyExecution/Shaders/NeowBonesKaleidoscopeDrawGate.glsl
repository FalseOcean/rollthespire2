// Only the compressed Bones-offer stage calls this. Rewards is a copy of the
// pickup arrival. The actual ordered groups and final curse are replayed later.
bool bones_kaleidoscope_draws_allow(RngState rewards) {
    uint at = plan_value(10u);
    uvec4 b = uvec4(conditions.values[at], conditions.values[at + 1u],
                    conditions.values[at + 2u], conditions.values[at + 3u]);
    uint groups = conditions.values[at + 4u];
    if (groups == 2u)
        for (uint i = 0u; i < 9u; ++i) next_u64(rewards);
    uint draws = groups == 3u ? 6u : 3u;
    for (uint item = 0u; item < draws; ++item) {
        uint rarity = uint(next_u64(rewards) >> 32u);
        uint rank = uint(next_u64(rewards) >> 32u);
        if (rarity - b.x <= b.y - b.x && rank - b.z <= b.w - b.z) return true;
        next_u64(rewards);
    }
    return false;
}
