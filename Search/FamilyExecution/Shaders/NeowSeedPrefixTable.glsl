/*__RT2_ORDINAL_PREFIX_LOOKUP__*/
bool prefix_hash_cache_advance(inout uint row, inout uint suffix_ordinal,
    inout uint tail4, inout uint64_t prefix_hash) {
    suffix_ordinal++;
    if(suffix_ordinal==PREFIX_HASH_BLOCK_SIZE) {
        suffix_ordinal=0u; row++;
        if(row>=prefix_hash_cache_value(1u))return false;
        prefix_hash=prefix_hash_cache_load(row);
        tail4=0x30303030u;
        return true;
    }
    if(!advance_seed_byte32(tail4,24u))return true;
    if(!advance_seed_byte32(tail4,16u))return true;
    if(!advance_seed_byte32(tail4,8u))return true;
    advance_seed_byte32(tail4,0u);
    return true;
}
