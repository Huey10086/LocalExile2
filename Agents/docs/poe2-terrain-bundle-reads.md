# Bundle reads during terrain generation

When a compressed bundle contains many small files, reading one file used to copy every compressed block. The reader now validates every block boundary and copies only the blocks passed to the decoder. The terrain cache reuses parsed reskin records and missing-file results. Virtual model selection still depends on the tile folder.

On a private two-seed Foundry replay the before and after runs had identical tile hashes, walk grids, placed objects and doodad counts. The second generation shared the first one's terrain cache. Host load, storage and cache warmth affect these timings. The data regressions check the allocation and read-count causes without a wall-clock threshold.
