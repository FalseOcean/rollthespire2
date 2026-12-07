#elif defined(SCOPED_COUNT_INTERVAL)
bool matches(uint64_t root) {
    uint missing = plan.v[0], remaining = plan.v[1];
    rng_initialize(root + make_u64(plan.v[2], plan.v[3]));
    uint64_t lower = make_u64(plan.v[4], plan.v[5]);
    uint64_t width = make_u64(plan.v[6], plan.v[7]) - lower;
    while (missing <= remaining) {
        uint64_t mantissa = next_u64() >> 11u;
        // The subtraction also excludes mantissas below the interval.
        if (mantissa - lower < width && --missing == 0u) return true;
        remaining--;
    }
    return false;
}
