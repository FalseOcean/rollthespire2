const int target_capacity = __TARGET_CAPACITY__;

// Each target row contains its rarity lane, original rank within that lane,
// minimum number shown, and minimum picks after accounting for copies.
bool awards(uint start, int targets, int draws, uint pool_start, uint pool_size, uint rare_need) {
    uint hits[target_capacity], rare = 0u;
    for (int t = 0; t < targets; ++t) hits[t] = 0u;
    for (int i = 0; i < draws; ++i) {
        uint card = reserved.v[pool_start + next_int(pool_size)];
        rare += card >> 31u;
        uint target = card & 0x7fffffffu;
        if (target != 0u) ++hits[target - 1u];
    }
    for (int t = 0; t < targets; ++t)
        if (hits[t] < plan.v[start + 4u * t + 3u]) return false;
    return rare >= rare_need;
}

// Each required pick needs its own round. Augment the matching so that an
// earlier flexible pick can move when a later target has only one option.
bool distinct_rounds(uint edges[10], int picks) {
    int owner[10], assigned[10], parent[10];
    uint taken = 0u;
    for (int i = 0; i < picks; ++i) assigned[i] = -1;
    for (int pick = 0; pick < picks; ++pick) {
        uint visited = 0u, active_goals = 1u << pick;
        int free_round = -1;
        while (active_goals != 0u && free_round < 0) {
            int goal = findLSB(active_goals);
            active_goals &= active_goals - 1u;
            uint available = edges[goal] & ~visited;
            while (available != 0u) {
                int round_id = findLSB(available);
                available &= available - 1u;
                visited |= 1u << round_id;
                parent[round_id] = goal;
                if ((taken & (1u << round_id)) == 0u) { free_round = round_id; break; }
                active_goals |= 1u << owner[round_id];
            }
        }
        if (free_round < 0) return false;
        taken |= 1u << free_round;
        while (free_round >= 0) {
            int goal = parent[free_round], previous = assigned[goal];
            owner[free_round] = goal;
            assigned[goal] = free_round;
            free_round = previous;
        }
    }
    return true;
}

bool grid(uint start, int targets, int groups, int draws, uvec3 lane_size,
          uint shown_rare, uint picked_rare, float base_rare, float uncommon, float increment, uint draft_lookup,
          int spare_rounds, bool extra_rare_needed) {
    uint rounds[target_capacity], rare_rounds = 0u, rare_count = 0u;
    for (int t = 0; t < targets; ++t) rounds[t] = 0u;
    bool sealed_deck = groups == 1;
    float offset = sealed_deck ? -0.05 : 0.0;
    for (int group = 0; group < groups; ++group) {
        bool offers_required_pick = false;
        uvec3 left = lane_size;
        int rank[target_capacity];
        uvec3 first_removed = uvec3(0xffffffffu), second_removed = uvec3(0xffffffffu);
        if (draft_lookup == 0xffffffffu) for (int t = 0; t < targets; ++t) rank[t] = int(plan.v[start + 4u * t + 1u]);
        for (int i = 0; i < draws; ++i) {
            float roll = next_float();
            precise float rare_threshold = base_rare + offset;
            precise float uncommon_threshold = rare_threshold + uncommon;
            uint lane = roll < rare_threshold ? 2u : roll < uncommon_threshold ? 1u : 0u;
            if (sealed_deck) offset = lane == 2u ? -0.05 : min(0.4, offset + increment);
            if (left[lane] == 0u) lane = (lane + 1u) % 3u;
            if (left[lane] == 0u) lane = (lane + 1u) % 3u;
            int pos = int(next_int(left[lane]));
            --left[lane];
            if (lane == 2u) { offers_required_pick = offers_required_pick || extra_rare_needed; ++rare_count; rare_rounds |= 1u << group; }
            if (draft_lookup != 0xffffffffu) {
                // A draft round draws three cards. Restore the original rank across at most two removals.
                uint original = uint(pos);
                if (original >= first_removed[lane]) ++original;
                if (original >= second_removed[lane]) ++original;
                uint base = lane == 0u ? 0u : lane == 1u ? lane_size.x : lane_size.x + lane_size.y;
                uint target = reserved.v[draft_lookup + base + original];
                offers_required_pick = offers_required_pick || (target >> 31u) != 0u;
                target &= 0x7fffffffu;
                if (target != 0u) rounds[target - 1u] |= 1u << group;
                second_removed[lane] = max(first_removed[lane], original);
                first_removed[lane] = min(first_removed[lane], original);
            } else for (int t = 0; t < targets; ++t) {
                if (lane != plan.v[start + 4u * t]) continue;
                if (pos == rank[t]) {
                    rounds[t] |= 1u << group;
                    offers_required_pick = offers_required_pick || plan.v[start + 4u * t + 3u] != 0u;
                    rank[t] = -1;
                }
                else if (pos < rank[t]) --rank[t];
            }
        }
        // This round can supply at most one pick. No later offer can recover a spent spare round.
        if (!sealed_deck && !offers_required_pick && --spare_rounds < 0) return false;
    }
    if (rare_count < shown_rare || rare_count < picked_rare || picked_rare > 10u) return false;
    uint edges[10], required_rare = 0u;
    int picks = 0;
    for (int t = 0; t < targets; ++t) {
        uint row = start + 4u * t, need = plan.v[row + 3u];
        if (uint(bitCount(rounds[t])) < max(plan.v[row + 2u], need) || need > uint(10 - picks)) return false;
        if (plan.v[row] == 2u) required_rare += need;
        for (uint j = 0u; j < need; ++j) edges[picks++] = rounds[t];
    }
    // Required rare identities already count toward the same rare-card minimum.
    for (uint j = required_rare; j < picked_rare; ++j) {
        if (picks == 10) return false;
        edges[picks++] = rare_rounds;
    }
    return sealed_deck || picks < 2 || distinct_rounds(edges, picks);
}

bool matches(uint64_t root) {
    /*__OPENING_ACTIONS__*/
    return true;
}
