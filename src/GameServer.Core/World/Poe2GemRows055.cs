using GameServer.Core.Accounts;

namespace GameServer.Core.World;

/// <summary>The BaseItemTypes rows of the 0.5.5 client's gems (build 26744644, data/poe2/gems.json of scripts/re/poe2/gems.py).
/// Characters kept their gems by row before <see cref="Character.SkillGems"/>, and 1.0 moved the rows: 934 of these 1188 name
/// another gem there and 248 none. The item hash is the same in both.</summary>
public static class Poe2GemRows055
{
    static readonly Lazy<Dictionary<int, (uint Hash, bool Support)>> Rows = new(() =>
    {
        var rows = new Dictionary<int, (uint, bool)>();
        foreach (var (text, support) in new[] { (Skills, false), (Supports, true) })
        {
            int row = 0;
            foreach (string part in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                if (part.EndsWith(':')) row = int.Parse(part[..^1]);
                else rows[row++] = (Convert.ToUInt32(part, 16), support);
        }
        return rows;
    });

    /// <summary>The gem of a row in 0.5.5: its item hash and whether it is a support; null for a row without a gem.</summary>
    public static (uint Hash, bool Support)? Find(int row) => Rows.Value.TryGetValue(row, out var gem) ? gem : null;

    /// <summary>A list saved by rows (<see cref="Character.Gems"/>) as the gems it means, or null when nothing tells which
    /// build's rows they are. A server only saves gems of its own table, all from one build, so a row that is no gem of the
    /// saved kind in one of the two rules that build out.</summary>
    /// <param name="current">The gems of the loaded data.</param>
    /// <param name="before100">The record itself shows that it was written before the server knew 1.0.</param>
    public static IReadOnlyList<SavedGem>? Read(IReadOnlyCollection<int> gems, Poe2Gems current, bool before100)
    {
        var old = Named(gems, Find);
        if (before100) return old;
        if (ReferenceEquals(current, Poe2Gems.Empty)) return null;
        var folded = Poe2SavedGems.FoldSupportPairs(gems);
        var now = Named(folded, row => current.FindRow(row) is { } gem ? (gem.Hash, gem.Kind == Poe2Gems.SupportKind) : null);
        // The paired format was introduced on 1.0.1. Never reinterpret these rows as 0.5.5 gems.
        if (!ReferenceEquals(folded, gems)) return now;
        if (old is null || now is null) return old ?? now;
        return old.SequenceEqual(now) ? now : null;
    }

    static IReadOnlyList<SavedGem>? Named(IReadOnlyCollection<int> gems, Func<int, (uint Hash, bool Support)?> find)
    {
        var named = new List<SavedGem>();
        // The quality and corruption of a socketed support are an entry of their own, and no gem's row.
        var states = gems.Where(Poe2Gems.IsSupportState).Select(Poe2Gems.DecodeSupportState).ToLookup(s => (s.Slot, s.Socket));
        foreach (int value in gems.Where(v => !Poe2Gems.IsSupportState(v)))
        {
            bool support = Poe2Gems.IsSupport(value);
            if (find(value & 0xffff) is not { } gem || gem.Support != support) return null;
            if (support)
            {
                var (_, level, slot, socket) = Poe2Gems.DecodeSupport(value);
                named.Add(new(gem.Hash, level, slot, socket, states[(slot, socket)].Select(s => new SavedItem(0, 0, 0, gem.Hash, 1,
                    Craft: new(Math.Min(s.Quality, (byte)Poe2Crafting.MaximumQuality), s.Corrupted), GemExperience: level)).FirstOrDefault()));
            }
            else
            {
                var (_, level, slot) = Poe2Gems.Decode(value);
                named.Add(new(gem.Hash, level, slot));
            }
        }
        return named;
    }

    // "row:" starts a run of consecutive rows, each word is the next one's item hash (HASH32 of the BaseItemTypes Id).
    const string Skills = """
        489: 7d7c14c2 4718d2ef a7fe65bf b36205e3 6b6943ff 620f3d1d a01a09a5 c7966db4 2e1beacd 900d0738 23ad03de ba78814a
        b5cfe397 1e1c9918 c04b2e02 29b9d596 eae73f6c 956deeb4 ea5fea13 1c6ed3e3 b67407de 3e1f5e02 2b188013 fae73127 08ef19f9
        fa742ca1 821fee40 f9a78165 a4a00671 8e779f08 5d928e9a dab3a56a 702484fe d0dcd523 5573381a 1864a85c 08ac3cce 30302832
        45affbe2 dfd35832 489f4423 d9e1328c c5bbe556 ccb22585 248fad73 807c2081 118e8991 2cea168d 0e832e49 90c5da54 3cab26c8
        2454b5d6 0f952968 e347e9db 3c5e5a32 17e5a33d fb9f2555 b2838e24 8ff0cdba 5dcd0b13 ecfef82a 6b2f9b49 b3fb75f5 3647ddf6
        3fc5e4e1 7aeb8646 da617b61 6f6f99b1 9cc1e7ad 3a185ff6 bfdd6331 d4172d37 563: 5d443341 b77047e8 d66bdb3c 496526c8
        31571bcd f1b411e1 731c23d5 7d82dfef 0e8e6ee9 56281c2b b67ee206 205c8bf1 0a71253b 474213e6 bb9cd004 08c4739b 2256a6d9
        88b458eb 7847a266 286ef5a1 13935b46 fcc08eca ac06a719 b80b8737 8c74403e faafd7be 3aa94a61 3e31852b 8b9884bb 08e64974
        3ed1d831 76b2dfe4 7938283f d8e6b6fc 8ebc8df0 247d3670 4d283128 581312aa 120fbb5f a879c985 b567626d c415e0b4 3b20f298
        e3332a9d f13801a0 5e45c0c2 c7adc5a4 5affcf40 7936f0b1 86809897 3795: 14c2be41 c3c97c93 00198932 df01861e e5fe84bb
        8ffba0b6 5a4a3d42 ce945767 15d03188 191cb34b 1baf797a 9a7531f7 3808: 056abf3a 334194f0 b54f8ced 3815: 67e492e7
        0c29ba15 5a90c378 e5ef1fda 692f2d8a 6911e26f 3dcfc06f b7cc31b9 dc1f6a8e 1129eae5 edc53e89 8bce3d73 d585d9b6 aff41973
        d077c230 a651c996 9ea39cfc 94ac484f 3866: 0d46185d 3869: 7a4e179a e2ab3221 3b9be90e 3873: 58a6d92a 47fea778 59dcd913
        2f0ff5cf 72a4c470 7b7757b4 129af030 beae408d f3aead45 c025c494 a31b9f1a fc1e8f12 f207b14d 80903acf 1cc4a323 ac0c4ca7
        66f08400 8ce15a1c 39c3de35 8c6da6ea e5034bda 22b7c82e 68f424fc 205113d2 1a4085e0 91f43910 6ffff436 879f061f a903961f
        ed725f6b 06859309 fd60d26c ca83854c 56897f48 3e1e1c23 304df14b 33072496 619d51db b8a5fe61 8353b955 debead46 97545a2a
        b160078a 9cb78cfd 7fc3b322 abf38d5d e459fc57 f3a8be76 2ed2ebf6 f964d518 d3c7451b 297069de eb3c2829 5203ab09 31d03f71
        c74b0f05 3099b289 f7b5ad2e ca96149e 2e58aaa5 12bf02df a05f89c6 6245234a 71dafa01 5852ee56 6af81f67 41c929ac 3941:
        4f7eabc4 e7a0e2bd e00d613b 98957598 11087f78 b8d955a7 e8cc6e3d 24c83d5e 3951: a230a352 01c9289f e04a8aa2 b4824c73
        068aa1d1 854bf7c6 4d80af52 071b636b 80e78024 17b9f6b5 429d79ba 8edb85f7 98eba45d 00d43d35 d47aa2f3 69cfb95f 65b1ac1f
        9434b0ac ae6e3004 fbbc07fa c23c314e 136ba6a1 30597093 4244: 700eb3ff 4279: b3b4df7a 64e40c08 c4f07bf6 23061012
        a2bae805 328db549 54d6a016 41bedad0 866b6146 09f7b424 e899b374 4291: 8f73f1e3 e46ad704 50a1d120 04d0c1b2 05917801
        c5dd9bac c911f233 0857abba 53f30158 196687e4 4302: ace3750c 038f384c d1358c5c a13e7ea9 2e134e4d 87397c42 cb9c7e49
        a7c6963b dc818fab ef2692cb 165db24e c39b8d8b 1dd496ab e5fdad27 38009ea0 b65acea1 9e77252e 5c7873b1 17049c0a 08324503
        7bca53de bdc461f0 a5f47a2a 59f3ea2a d227aedc f1619aeb f4a34171 9c6286e8 3ca91e61 c82d2c15 a635099e 00c82eaf 3aa2bd46
        4a158789 4b2d8355 bde6e5f2 504540ee 1cefb02a baef26a3 a5694ca5 a9e4df78 f1b117f6 c846bfdf c926a412 b2d287b7 1c3a9004
        7c8d5658 3bda441b 63204ad4 714bd8eb b2212264 93b3f9ed 81d54f02 84f8395b 2702ca69 d633db68 bea00964 e09d89d7 fd90781b
        4b0c62df e98f09e5 a387da41 b0227f27 0fbae490 fe4d5abc e4205768 d90d20ed 40180e61 aa4eebf6 7e275164 7f2bed5e 036c8527
        61d2eaef a9acbce9 0ae57e44 cd8e1898 2d95b2cd c9cce9c9 d13390fc bb765cf5 01dc4023 4acd3ae1 bed25d4f a1c5bc72 8899b2cc
        fc29a06b 73ddd844 a45f69b1 64502a32 283b8810 7e67d72e c3dec979 aaa39f0f d187f6ab 4404: 857190af ecce86ee d185bca2
        3febb7f5 40fa57a5 3a8a6615 8c33e1b0 26a7995e e7ec150a 97c5fc0b 560ec19c a62cf2f3 a30e85f8 3b1ce964 30b03637 13473039
        edcf2ddd 0723652c b3fcf53e 2fbd37c3 92a99a3e 55252df1 4429: 3dd8a25a f3943660 1f3f8a73 4477: 94c913f3 ba7833a0 4481:
        49d070e9 4496: 29577ee4 cf3ab694 0e0da9f3 5918926b 794d5c1c 1ebab663 7a8625b3 4b7f8a99 75f9e081 a3932f91 61566e08
        197bfa62 c671144d 8353d461 8b2a91b5 172f4d9a 4514: d2e5ab5e 9d2ecc82 b8a66f82 b596fe0f 4731: 2eab6849 6035fec4 4737:
        61cdf89e b44d1969 fc7db343 b31c9cec a45209c9 bcc85db8 e135fca8 e173806f 6185354e 0a7bfbff 12cc47d7 4fab0c38 dbb4b9fd
        373c9f6c f8cf36ac b298c1f6 0a809d8b d3f088ba c03f8f82 df3f0500 ffb8aac0 4759: eb7fba64 7453efa1 ba78d21d 80be70c0
        0d87d0d5 2b433ee4 129682d3 6cdd9fd5 f8da1a76 04b16574 94538b3f ed904d2a 004351e2 741fc08d d8883ed8 2a7e4b65 e09fb4da
        489e2220 65e40f1a 47f47160 425b1f86 d3698254 b6615231 ef6be594 313512cb 0adb9dc9 b4830cf6 e573dfb1 e6dd7c7c 66e8e668
        20beca76 042c27f4 c019a4a2 82d29565 c7f10198 4872: d2864912 b3dfd16a 4887: a5ba91c3 e8021cb6 cfbffa8a 91e0345d
        dc4279b5 28f0bdb0 a3096366 e14ae4e5 498bee47 e7a08f7c a2c7f819 e2ff1675 8ef01db0 bae455af 8563563d 4964: d43265f2
        8e711d01 8ff968da cffe6c9f 3d1a27a2 6bf4bfc3 e8d08c81 537d2266 4993: f908e6c7 53a48fca 4996: d9055d1c 46ec2e0b
        97bd113b 477f6ec9 9b6b810f 5013: f6d770f2 5025: 58191e1d 8e47c906 0b99ec86 5048: 03ab6a26 19ccbb77 5051: a6c9e8f6
        b05ff81c 32c51b9c 595d5dd8 593a246a 5058: c1bf7565 73af926c 5233: ae477e62 f9b18bbb 5242: 29986965 67dd0ee2 f98ec8d4
        00f27b14 5249: e6fb9837 7805844b 6cc36091 dff85018 be639fd7 da506df1 55061770 a6e51e28 220b9f5e 6ab1c9c3 30eed734
        985e44dc b360d6a4 65041ab7 5264: 66eaef73 2318bbb4 99ef205a d4255120 40512121 5485: b63720f0 5487: 7c7ba926 5490:
        c65dc363 d78c07e5 5493: 96ad1002 31aa1c06
        """;

    const string Supports = """
        561: 3875bd27 5a5ddd28 3833: fe864b0f 3867: f413a761 6ba156ad 3872: 737f71a1 3949: 3ce8d5e0 6d733fce 3974: 7d6d4de7
        a07b3102 847780ed f34c07c9 6f420f44 533a6beb 1c5a0cc1 15cc1fe4 551d17cf ef1cf52b 152b4c75 eeccb257 db686810 24335e45
        50d50c47 72bd7287 efae8b22 5771c5ef 3a0841c9 5fba0c8c 73c8a743 e988f5f3 b696137e e1b6f2e2 4bebdeff d155b820 2e0b5ceb
        26feb61f ceeb2a3c f7e1447d 35342085 4bd77c0f b9409ebe 8d0bff6d f38aa932 c93fbaa1 493fda8b 6c09bc25 a4c96f50 4056df0a
        0a40df47 fb4e3e50 605b6a51 7d89c4db 6e3b88a2 90f90623 9074b4aa 40aa70e7 4c5ab32a 343146c3 7cda2590 7b53f2cf d2c2d8bb
        561237a3 feaaed6a 180db746 032ebe5b 728c3422 1290bc19 f7f35e6b 1a9c6cf8 268f7809 e1ac6b16 3a12f46c f581b1cb fc8108a3
        8795c11b 81fbc625 36af45a9 d39a3b43 2a4b924f 41b25010 4667e662 cd29ff28 ec3b544e b1315b87 431b9b59 d359aa80 1a78ba77
        1300bb8a 90dec3aa 1a7dfc6c 4b9c9c7b a04706bb d3521c84 ff84ff2a 49186422 59e7da2a 2b55a870 92357b8e 0fb436a8 e93a2322
        cac92b00 83618f29 ba318f02 a15568ac 68ffec85 4b177f22 b3920181 ef67cc98 33bfb744 c1dac921 1a608e1e 923eb282 5a2654a8
        0f70baff f92f294e e111a81d 1cdf5789 7d717b00 0527ee30 48d27bed 9dc4690a 17c12bd6 f8641465 56c1e111 ee4fab52 37d0da6c
        a3958d84 dd5b22aa 6018eb5e fea783f8 12861a1e ceb25d3f d747dfee 74e47cba 4870b76a 116034b0 752502be da5106b7 89189fda
        27cb2789 b1ec37d7 c1a419f0 bcb10def c04c0f7c 68093401 121c4e9e 4aea51f6 a5258657 add140be 679fbf42 3a558cf6 bb81e38f
        5e6dc07b b673c287 83503195 b9a7e3d5 13bec281 74a21ff0 9e0b2671 3dedf123 abe1f4d0 8c32ad96 6d5c7f12 ad8fe1dc bea29aa6
        3fd3cda8 37fbb442 9cfdada5 2273d3aa 9df9ea81 26a74140 9d8f6ed3 53f266f1 1a20fb03 6f1e57a6 bc51d325 4eb4b71c bedc8ddf
        90c4e39a e28682f5 3deece50 a765d808 9ef2224a fd6c65fe 6163fd9f 023ec5f4 edc38ad5 89a95060 aca74dec 2452fea2 c8540401
        6b0b60d3 d2dbd3b2 38556c03 2b042879 bab248ea 7ed42857 769a96b0 68397a9c f8d6792b ebe9a691 dd887482 d6d0618e 1cc7dfdb
        64835826 994bc6dd 042ab00d 75c27e04 18180eee 7ce320fb e74c044f acac2c06 a424a60a 38e5fab7 d5b86c43 1657f1fe 1d36a2b4
        02509234 62f71787 af20c846 a4d1eb3f de0257ff 5cb98b55 7148af58 0c47e751 c371e412 bdbdb827 26d3d34c 9b9f556b 1302c8f4
        89e13c25 c3a563f0 2de94731 1c93572c 474c1ff5 7d998857 d1cc0f3c 359b0800 a3977dc7 d817996f 21307500 906e5d20 dd3a8aef
        e4f7efac 981d8eb1 717fcd26 7da006e4 f9b2640e ab331ec9 262fdcad 60d94cac 466179b2 664b81ba 8dc03140 55cd63e9 0a3bd255
        c0b7a833 fd0ae9db 459fdd36 c3665071 2b10b3cc 6651e4f5 ca48001f f528b77f ef6d770c 883c7d97 d22cb584 9c7f6169 f5392afb
        ff478dbb ab674544 79c13177 1898ae63 55dc9aad 873080d3 548ab841 f7008cdf ffe61f04 4426: 6e1ce88a 58d899a7 0cc8bd95
        4479: f68ce514 ac3e2538 4482: 6d6731d0 cfebe451 91dad346 c9c842cf 1b8824f2 3b851595 6fa216f7 259a62d5 1430ed37
        50d2089d 34e5ea62 786ff0d6 4501a1c7 8a6c1e3a 4518: c12c7d09 216c7f4b 9d27fed8 99a641ec cb734cb9 2c4f3df7 40433073
        73cfe4a3 0a41b3e2 340795ad 843e5e6e 70923a2a 13031d84 d437c859 130e4b46 61e39e01 c14ab772 092eee65 6e2c5230 2d48e5c4
        8cb19cad 60920daf 35c3c13c bec8ac54 db1e9f7c f946abb7 e1819b5e 98319b35 cb9268d7 6a188afb 0643ad71 9477ed06 c380e237
        f2c99d85 2a58697a de572e31 7ee037d8 092c1ae1 c4e546c1 385a348e 1839e6fd 8b3f27f8 eacdde95 a61d4cf1 144b141f e09cfdce
        349e2a89 6c3ece3c 1928c527 e934d8ac 67625b67 60a9debd 0f613741 5ecd3c3f 6955bd48 4febeeab 4947329f d84d88be 7ceae3c4
        f923d87d e1f32949 8367a324 17d7914e 780bf7c7 329405a7 82ca1b41 35852fc4 82de530e e3a6b2e1 b2ea8283 0eab87e8 f4c061c3
        19d886d4 ef0351f3 8f7ddaac 7acc577e d04bee45 5c8b9223 df92c966 d677fa4f 168be41e 704acbe8 9b54ed96 7e5d6046 351d6fa1
        faa9f74d a5022063 de570d98 d2d7a150 34fb3709 633c5efa e1c9a2ab 1c754fb2 66c4dc6c 800f8919 3878315b 35cdfff2 5496c4df
        d9f23fa4 c490c1c0 6c82dcb3 2e4ab25e 73545fe5 475818f6 c2857074 b044969c a63ea5a5 0c2aad66 2c012f37 a656c456 f49eac54
        583cedfa 92153750 2d74abd6 458089eb aa667864 6b8ca942 1b32b96b 41f5090b 5f8e6b3b 1a9c822f 17934019 40b6da5c 26a8480e
        f28d9c35 c9bdd716 ec2f6571 a9ea2d35 0207a9d9 d7e2d8db 980bc72b b1f69fb6 453ad1a2 6296366c 5078bd89 47c1f92d 52c5eac0
        00883ac8 63abcdda 4de5c492 49b2fbd6 603acb09 134f5b35 f790111a 3f8e80e8 983e3561 d7db8743 d13c9a6e e45bb9b4 2891fb1f
        41ff3b6f 5c62b144 3f278821 ca258dcd be685fff bdf7d6aa 5f9727d3 7dc47bde cc4cb021 7589ad68 a787a1a4 da08f83d 6ede1484
        e3cf56fa 322532ab de072654 71099ac5 297848be 69fc72a8 e16f40f9 65fa1703 b7f09c94 50bf7bc1 95cb5863 85ac756f 0704d591
        bf7c56ee adbee9f6 f97f19b4 9d481ad4 365ae577 ea745417 7e18a2c2 d2a6bb4e bd75bb6a 3ba51efc f5e98e4a 4f9f934b 72562704
        365582a3 94b858fe d87790db f3075431 98478dc1 5f11a55c 19785784 a6ef6b19 3171b43a 53e7ae4a f4788fc0 4f177cf8 8720995f
        13bc4a0b a41079e8 7b780da9 11e37505 f71a9578 e57f5dba 2930a530 c992eff5 dc07b998 e26f6434 b1a418ff 4733: 328d3594
        1f6ce156 6ce956fe 6e5a1404 4794: 3295caa5 956a314d 27c41c80 c30f617a c4d66c7a 7d755516 dc782153 f5a44ca7 c9f1927d
        0c407c43 f0342420 55ec7899 13f91e42 74ec8eda e5c06fcd a736c6e5 1e2d90c6 505fd22e 5ba896ef 683192ac b3439e7e e8616019
        fe4d4812 6d9fa1cd 64d52bf8 f1919826 8d4f7c5f 809732e2 d7f85488 666a16af 3e1f96ef b114535e b1d413c5 78b65ad7 b14d8066
        32e60a84 2eddf361 715aee66 a19f3cdf a892180a cb882afa 517b1381 f917848b 8c1d27b1 e48eac11 8730d25e 751bc699 b963fc14
        1c2db836 13431f00 9b243255 384bb9dd ca60d8fc 83afb0b8 ca4f05f8 f4bb86fd 309954ff 6fd71912 275a5d05 dd611c52 7e6562e2
        927c7722 61f481e3 7c8c0d7a c88af493 1ecdb0b4 2bd4e928 f5ab2bb5 683f1a29 d7ccd0f0 519a8730 3cafe744 aa2abf22 5ad636ac
        25b72375 98f2e495 f920c886 9b88e3a1 4995: d509e0f2 5014: ca9250a6 3adba398 c15e8663 73fd18d9 626601ed 5361bdcf
        8235b430 b509a042 a6337ee8 11db387a 037bedce 5028: 3944507d 3114f828 e207a44a 18c1d9d0 b3c022b8 fe9cd7fd 3c7fab67
        e8d44ca0 3d19e89c 6af5da17 523d5a5c 4a73cf92 c35364a3 71be6f8f cc60c603 39bc9d4d 5811b588 1377fc82 ed9036e0 104ea529
        5241: b8e49d61 5246: deec10ff fd4962ea accdbd47 5263: 2038ec31 5269: 3acdc5ae 5486: 932c232d 5488: 73e6e9b0 0e77d4ee
        """;
}
