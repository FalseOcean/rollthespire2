#define RT2_W_EFFECTIVE_EVENT_PREFIX

bool shuffle_event_prefix(uint offset, uint count) {
    uint eligible = data.v[offset];
    if (eligible == 0u) return false;
    uint first = data.v[offset + 1u], first_limit = data.v[offset + 2u];
    uint second = data.v[offset + 3u], second_limit = data.v[offset + 4u];
    uint rank = uint(bitCount(eligible));
    bool needs_eligible_cursor = false;
    for (uint tail = count - 1u; tail > 0u; --tail) {
        uint selected = next_int(tail + 1u);
        uint bit = 1u << selected;
        if (((first | second) & bit) != 0u) {
            uint limit = (first & bit) != 0u ? first_limit : second_limit;
            // This identity now occupies the last eligible position of the
            // live prefix. Skipping raw zero can reduce its final rank by one.
            if (rank > limit + 1u) return false;
            if (rank > limit) needs_eligible_cursor = true;
        }
        rank -= (eligible >> selected) & 1u;
        // The selected position is the only live entry changed by this swap.
        eligible = bitfieldInsert(eligible, eligible >> tail, int(selected), 1);
        first = bitfieldInsert(first, first >> tail, int(selected), 1);
        second = bitfieldInsert(second, second >> tail, int(selected), 1);
    }
    return ((first | second) & 1u) == 0u &&
        (!needs_eligible_cursor || (eligible & 1u) != 0u);
}

bool effective_event_prefix(uint offset, uint count) {
    u64vec4 parent = fork_world_shuffle();
    bool matched = shuffle_event_prefix(offset, count);
    restore_world_parent(parent);
    return matched;
}
