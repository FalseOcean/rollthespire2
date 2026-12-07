// Each physical ordinary slot is evaluated against the two stock bounds used by
// NormalMerchantRelicProjector. An unknown eligibility can change both the
// rank within one rarity and the rarity reached by an exhausted bag.
const uint SHELF_FALLBACK = 0xffffffffu;
const uint POSSIBLE = 0u;
const uint CERTAIN = 1u;
const uint RANKS_PER_BAG = 15u; // At most three draws per merchant and five merchants.
const uint ROWS_OFFSET = 23u;

bool can_complete_potion_inventory() {
    if (plan.v[4] == 0u) return true;
    if (plan.v[4] == 1u) return false;

    // This list starts fresh at each shop. Metadata preserves source list order.
    uint removed[3];
    for (uint slot = 0u; slot < 3u; slot++) {
        float roll = next_float();
        uint rarity = roll <= .1 ? 2u : roll <= .35 ? 1u : 0u;
        uint candidates = 0u;
        for (uint i = 0u; i < plan.v[6]; i++) {
            bool present = true;
            for (uint j = 0u; j < slot; j++) if (removed[j] == i) present = false;
            if (present && (reserved.v[plan.v[5] + i] >> 1u) == rarity) candidates++;
        }
        if (candidates == 0u) return false;
        uint pick = next_int(candidates);
        for (uint i = 0u; i < plan.v[6]; i++) {
            bool present = true;
            for (uint j = 0u; j < slot; j++) if (removed[j] == i) present = false;
            uint entry = reserved.v[plan.v[5] + i];
            if (!present || (entry >> 1u) != rarity) continue;
            if (pick == 0u) {
                if ((entry & 1u) == 0u) return false;
                removed[slot] = i;
                break;
            }
            pick--;
        }
    }
    return true;
}

// Reserve the next eligible position. Every returned rank identifies a bag,
// an eligibility bound and a zero-based draw index. Exhausted Rare yields Circlet.
uint consume_bag_rank(uint rarity, uint bound, inout uint draws[6]) {
    for (uint lane = rarity; lane < 3u; lane++) {
        uint bag = lane * 2u + bound;
        uint stock = plan.v[8u + lane * 5u + 3u + bound];
        if (draws[bag] < stock) {
            uint rank = draws[bag]++;
            return bag * RANKS_PER_BAG + rank;
        }
    }
    return SHELF_FALLBACK;
}

#ifdef SHELF_RAW_TAIL_GATE
bool raw_tail_may_match(uint64_t root) {
    uint cursor = ROWS_OFFSET + plan.v[1] * 3u;
    uint groups = plan.v[cursor++];
    for (uint group = 0u; group < groups; group++) {
        uint bucket = plan.v[cursor++];
        uint length = plan.v[cursor++];
        uint count = plan.v[cursor++];
        uint positions[6];
        uint deadline[6];
        for (uint i = 0u; i < count; i++) {
            positions[i] = plan.v[cursor++];
            deadline[i] = plan.v[cursor++];
        }
        rng_initialize(root + __UPFRONT_HASH__);
        for (uint i = 0u; i < bucket; i++) next_u64();
        uint64_t child = next_u64();
        rng_initialize(child);

        // The raw tail needs only the positions of the required targets.
        // Each Fisher¨CYates draw swaps the selected token with the last.
        uint remaining = count;
        for (uint draw = 1u; remaining != 0u; draw++) {
            uint last = length - draw;
            uint chosen = next_int(last + 1u);
            for (uint i = 0u; i < count; i++) {
                if (positions[i] == SHELF_FALLBACK) continue;
                if (positions[i] == chosen) {
                    positions[i] = SHELF_FALLBACK;
                    remaining--;
                } else {
                    if (draw == deadline[i]) return false;
                    if (positions[i] == last) positions[i] = chosen;
                }
            }
        }
    }
    return true;
}
#endif

bool matches(uint64_t root) {
#ifdef SHELF_RAW_TAIL_GATE
    if (!raw_tail_may_match(root)) return false;
#endif
    uint ranks[20]; // [shop][left or middle][possible or certain]
    uint draws[6];  // [rarity][possible or certain]
    for (uint i = 0u; i < 6u; i++) draws[i] = 0u;
    uint requestedShops = plan.v[0], knownShops = requestedShops;

    rng_initialize(root + __SHOPS_HASH__);
    for (uint shop = 0u; shop < requestedShops; shop++) {
        for (uint slot = 0u; slot < 2u; slot++) {
            float roll = next_float();
            uint rarity = roll < .5 ? 0u : roll < .83 ? 1u : 2u;
            uint at = shop * 4u + slot * 2u;
            ranks[at + POSSIBLE] = consume_bag_rank(rarity, POSSIBLE, draws);
            ranks[at + CERTAIN] = consume_bag_rank(rarity, CERTAIN, draws);
        }
        if (shop + 1u == requestedShops) break;
        // Slot three uses the shop-only bag while it has stock, then starts at Common.
        if (shop >= plan.v[3]) consume_bag_rank(0u, POSSIBLE, draws);
        if (shop >= plan.v[2]) consume_bag_rank(0u, CERTAIN, draws);
        if (plan.v[4] != 0u) {
            u64vec4 afterRolls = u64vec4(s0, s1, s2, s3);
            for (uint i = 0u; i < 3u; i++) next_u64(); // Three prices precede potions.
            if (!can_complete_potion_inventory()) {
                knownShops = shop + 1u;
                break;
            }
            s0 = afterRolls.x; s1 = afterRolls.y; s2 = afterRolls.z; s3 = afterRolls.w;
        }
        for (uint i = 2u; i < plan.v[7]; i++) next_u64();
    }

    // Preserve all preceding UpFront forks, including shared and empty allocated
    // buckets. Only lanes actually drawn need their private shuffle replayed.
    rng_initialize(root + __UPFRONT_HASH__);
    uint64_t forkSeed[3];
    uint lastBucket = 0u;
    for (uint lane = 0u; lane < 3u; lane++) {
        if (draws[lane*2u] + draws[lane*2u+1u] > 0u)
            lastBucket = max(lastBucket, plan.v[10u + lane*5u]);
    }
    for (uint bucket = 0u; bucket <= lastBucket; bucket++) {
        uint64_t child = next_u64();
        for (uint lane = 0u; lane < 3u; lane++)
            if (plan.v[10u + lane*5u] == bucket) forkSeed[lane] = child;
    }

    // A token identifies one physical entry across lanes. Keep both bounds'
    // tokens until they agree; comparing only relic IDs could erase uncertainty.
    uint tokens[90]; // Six bags times RANKS_PER_BAG.
    for (uint lane = 0u; lane < 3u; lane++) {
        uint bag = lane * 2u;
        uint needPossible = draws[bag + POSSIBLE], needCertain = draws[bag + CERTAIN];
        if (needPossible + needCertain == 0u) continue;
        uint offset = plan.v[8u + lane*5u], length = plan.v[9u + lane*5u];
        uint permutation[__LANE_CAPACITY__];
        for (uint i = 0u; i < length; i++) permutation[i] = offset + i;

        rng_initialize(forkSeed[lane]);
        uint possible = 0u, certain = 0u;
        for (uint left = length; left > 0u && (possible < needPossible || certain < needCertain); left--) {
            uint chosen = left > 1u ? next_int(left) : 0u;
            uint token = permutation[chosen];
            permutation[chosen] = permutation[left - 1u]; // Fisherâ€“Yates tail has now been drawn.
            uint flags = reserved.v[token] & 3u;
            if ((flags & 1u) != 0u && possible < needPossible)
                tokens[(bag + POSSIBLE) * RANKS_PER_BAG + possible++] = token;
            if ((flags & 2u) != 0u && certain < needCertain)
                tokens[(bag + CERTAIN) * RANKS_PER_BAG + certain++] = token;
        }
    }

    for (uint row = 0u; row < plan.v[1]; row++) {
        uint at = ROWS_OFFSET + row * 3u;
        uint firstShop = plan.v[at], endShop = plan.v[at + 1u], target = plan.v[at + 2u];
        if (endShop > knownShops) continue; // An unobserved shop keeps this row possible.
        bool keep = false;
        for (uint slot = firstShop * 2u; slot < endShop * 2u && !keep; slot++) {
            uint possible = ranks[slot*2u + POSSIBLE], certain = ranks[slot*2u + CERTAIN];
            if (possible != SHELF_FALLBACK) possible = tokens[possible];
            if (certain != SHELF_FALLBACK) certain = tokens[certain];
            keep = possible != certain || (possible == SHELF_FALLBACK ? 0u : reserved.v[possible] >> 2u) == target;
        }
        if (!keep) return false;
    }
    return true;
}
