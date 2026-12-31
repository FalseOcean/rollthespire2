            if (batch.values[4u] == 2u) {
                // Only the startup probe uses triples. Live output is ABI1.
                uint slot = atomicAdd(header.values[6u], 1u);
                if (slot < batch.values[6u] && slot < batch.values[5u] / 3u) {
                    uint dst = slot * 3u;
                    output_ordinals.values[dst] = ordinal;
                    output_ordinals.values[dst+1u] = uint(root);
                    output_ordinals.values[dst+2u] = uint(root >> 32u);
                } else atomicExchange(header.values[3u], 1u);
            } else {
#ifdef N_DENSE_FOLLOW_UP
                if (N_DENSE_FOLLOW_UP(root))
#endif
                    append_ordinal(ordinal);
            }
