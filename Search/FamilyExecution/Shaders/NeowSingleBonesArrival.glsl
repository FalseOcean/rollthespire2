{
    if (a != __RT2_SOURCE__ && b != __RT2_SOURCE__) return false;
    uint partner = a == __RT2_SOURCE__ ? b : a;
    uint rule = conditions.values[__RT2_ARRIVALS__ + partner];
    uint draws = rule & 255u, arrivals = rule >> 8u;
    uint first = plan_value(12u); // 255 permits either acquisition order.
    uint first_order = first == 255u || first == __RT2_SOURCE__ ? 0u : 1u;
    uint order_limit = first == __RT2_SOURCE__ ? 1u : 2u;
    if (order_limit == 2u && (arrivals & 8u) != 0u) return true;
    RngState nc = non_combat_rng(root);
    next_u64(nc); // Bones forks its own child before either pickup.
    // Try the observed pickup first, then after the real partner. The latter
    // can have several NonCombat arrivals if it is a capsule.
    for (uint order = first_order; order < order_limit; order++) {
        if (order != 0u) {
            if (first_order == 0u && draws == 0u) arrivals &= ~1u; // already tested at the initial arrival
            if (draws == 255u) {
                for (uint bundle = 0u; bundle < 2u; bundle++)
                    if (next_int(rewards,100u) != 0u)
                        for (uint card = 0u; card < 3u; card++) next_u64(rewards);
            } else for (uint i = 0u; i < draws; i++) next_u64(rewards);
        }
        for (uint mask = order == 0u ? 1u : arrivals; mask != 0u; mask &= mask - 1u) {
            RouteRngState state;
            state.non_combat = nc;
            state.rewards = rewards;
            uint advance = uint(findLSB(mask));
            for (uint i = 0u; i < advance; i++) next_u64(state.non_combat);
            if (/*__RT2_OBSERVE__*/) return true;
        }
    }
    return false;
}
