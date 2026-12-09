        root ^= root >> 33u;
        root *= prime2();
        root ^= root >> 29u;
        root *= prime3();
        root ^= root >> 32u;
