            uint slot = atomicAdd(header.values[6u], 1u);
            if (slot < batch.values[6u]) {
                uint dst = slot * 3u;
                curse_survivors.values[dst] = ordinal;
                curse_survivors.values[dst+1u] = uint(root);
                curse_survivors.values[dst+2u] = uint(root >> 32u);
            } else atomicExchange(header.values[3u], 1u);
