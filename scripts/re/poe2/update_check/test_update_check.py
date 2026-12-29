"""python -m unittest discover -s scripts/re/poe2/update_check -p "test_*.py"

The matching against the two stored builds, whose real id table was worked out by hand (EXPECTED), and with entries
removed or altered on purpose. No client executable is needed.
"""
import base64
import copy
import os
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(HERE))))
sys.path[:0] = [HERE, os.path.dirname(HERE)]
import compare  # noqa: E402
import match  # noqa: E402
import reference  # noqa: E402
import tables  # noqa: E402

# Client 26744644 -> 27491293, read by hand from both executables (code id, shift). 0xa2, 0x313-0x315 and
# 0x34b-0x350 could not be pinned by hand either.
EXPECTED = reference.parse_shifts('0d:5,55:11,92:12,a3:13,e9:14,113:18,1c9:19,1d8:21,1fc:24,1ff:25,200:27,238:28,23e:29,248:30,24f:32,'
                                  '2bb:33,2f1:36,30b:38,30f:39,317:45,351:47,358:48,36c:49')
# The three ids 0.5.5f inserted (wire 0x2f1-0x2f3) have no code id; 0x2f1 was found by hand.
INSERTED = {0x2f1: 0x312}


class Matching(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.old, cls.new = reference.load('26744644'), reference.load('27491293')
        cls.result = match.pair(cls.old, cls.new)

    def expected(self, wire):
        code = self.old['codes'].get(wire)
        return INSERTED.get(wire) if code is None else reference.to_wire(EXPECTED, code)

    def test_no_pair_contradicts_the_table_made_by_hand(self):
        wrong = {hex(i): hex(r['new']) for i, r in self.result.items()
                 if r['new'] is not None and self.expected(i) is not None and r['new'] != self.expected(i)}
        self.assertEqual({}, wrong)

    def test_most_messages_are_paired_and_the_strong_ones_dominate(self):
        by = [r['confidence'] for r in self.result.values()]
        self.assertGreaterEqual(by.count('unique'), 350)
        self.assertLessEqual(by.count('unknown'), 290)

    def test_the_only_place_is_never_a_wrong_one(self):
        for i, r in self.result.items():
            if r['new'] is not None or self.expected(i) is None: continue
            place, _ = match.bounded(self.result, i, self.new, self.old)
            if place is not None: self.assertEqual(self.expected(i), place, hex(i))

    def test_the_known_layout_changes_are_seen(self):
        old, new = self.old, self.new
        for wire, there, change in ((0x5f, 0x6a, ['before field 5: + u32 u32 u32 u8 u8']), (0x247, 0x264, ['before field 3: + u8'])):
            self.assertEqual(change, compare.layout_change(old['cs'][wire]['writers'][0]['layout'], new['cs'][there]['writers'][0]['layout']))
        self.assertEqual((15, 29), (compare.size(old, 0x5f), compare.size(new, 0x6a)))
        self.assertEqual((8, 9), (compare.size(old, 0x247), compare.size(new, 0x264)))

    def test_the_known_layout_changes_are_on_the_live_list(self):
        listed = {r['old']: what for r, what in compare.live(compare.messages(self.old, self.new, REPO))}
        for wire in ('0x5f', '0x247', '0x362'): self.assertIn(wire, listed)
        self.assertEqual('id and layout', listed['0x5f'])

    def test_the_same_build_has_no_changed_layout(self):
        same = compare.messages(self.new, self.new, REPO)
        self.assertEqual([], [r['old'] for r in same['messages'] if r.get('changed')])

    def strong(self, n=40):
        return [i for i, r in self.result.items() if r['confidence'] == 'unique' and i in self.old['cs']][::4][:n]

    def test_a_message_removed_from_the_new_build_is_unknown(self):
        gone = self.strong()
        new = copy.deepcopy(self.new)
        for i in gone:
            for part in ('cs', 'sc', 'cases'): new[part].pop(self.result[i]['new'], None)
        after = match.pair(self.old, new)
        self.assertEqual({}, {hex(i): after[i]['new'] for i in gone if after[i]['new'] is not None})

    def test_a_reference_entry_removed_leaves_its_new_id_unpaired(self):
        gone = self.strong()
        old = copy.deepcopy(self.old)
        for i in gone:
            for part in ('cs', 'sc', 'cases'): old[part].pop(i, None)
        after = match.pair(old, self.new)
        taken = {r['new'] for r in after.values()}
        self.assertEqual([], [hex(i) for i in gone if self.result[i]['new'] in taken])

    def test_a_reference_entry_altered_is_unknown(self):
        old = copy.deepcopy(self.old)
        picked = self.strong()
        for n, i in enumerate(picked):
            # Another function's fingerprints: nothing of this message is true any more.
            for part in [w['f'] for w in old['cs'][i]['writers']] + [b['f'] for b in old['cs'][i]['builders']]:
                f = old['functions'][part]
                if not f: continue
                f.update({k: f'altered{n}{k}{part}' for k in ('l0', 'l1', 'l2') if k in f}, sh=[n])
            old['cases'].pop(i, None)
            old['sc'].pop(i, None)
        after = match.pair(old, self.new)
        self.assertEqual({}, {hex(i): after[i]['new'] for i in picked if after[i]['new'] is not None})

    def test_two_reference_entries_swapped_are_not_mapped_across(self):
        a, b = self.strong(2)
        old = copy.deepcopy(self.old)
        for part in ('cs', 'sc', 'cases'):
            x, y = old[part].pop(a, None), old[part].pop(b, None)
            if y: old[part][a] = y
            if x: old[part][b] = x
        after = match.pair(old, self.new)
        # The code of the two ids crossed: at most one of them can stand, and its partner is unknown.
        self.assertLessEqual(sum(after[i]['new'] is not None for i in (a, b) if i in after), 1)

    def test_a_build_against_itself_moves_nothing(self):
        same = match.pair(self.new, self.new)
        self.assertEqual({}, {hex(i): r['new'] for i, r in same.items() if r['new'] not in (None, i)})


class Parts(unittest.TestCase):
    def test_references_hold_only_hashes_ids_and_layouts(self):
        for build in ('26744644', '27491293'):
            ref = reference.load(build)
            for f in ref['functions'].values():
                if f: self.assertLessEqual(set(f), {'n', 'l0', 'l1', 'l2', 'c0', 'c1', 'c2', 'sh'})
            for l in ref['cases'].values():
                for c in l: self.assertLessEqual(set(c), {'at', 'ids', 'n', 'l0', 'sh', 'calls', 'strings'})

    def test_stat_keys_are_moved_by_the_names_beside_them(self):
        pack = lambda names: dict(ids=base64.b64encode(b''.join(map(tables.id_hash, names))).decode())  # noqa: E731
        with tempfile.TemporaryDirectory() as repo:
            world = os.path.join(repo, 'src', 'GameServer.Core', 'World')
            os.makedirs(world)
            filler = [f'filler_{i}' for i in range(0x20)]
            with open(os.path.join(world, 'Poe2SkillStatKeys.cs'), 'w') as f: f.write('["fire_damage"] = 0x21,\n["old_stat"] = 0x22,\n')
            with open(os.path.join(world, 'ThingPoe2.cs'), 'w') as f:
                f.write('// cold_damage\nconst uint Cold = 0x23;\nconst uint Fire = 0x21; // fire_damage\nconst uint Other = 0x24; // fire_damage\n')
            got = tables.stat_keys(repo, pack([*filler, 'fire_damage', 'old_stat', 'cold_damage']), pack(['new', *filler, 'fire_damage', 'cold_damage']))
        self.assertEqual([('fire_damage', '0x21', '0x22'), ('old_stat', '0x22', None)], [(k['name'], k['old'], k['new']) for k in got['table']])
        self.assertEqual([('cold_damage', '0x23', '0x23'), ('fire_damage', '0x21', '0x22')], [(k['name'], k['old'], k['new']) for k in got['inline']])

    def test_shift_table_round_trip(self):
        table = reference.parse_shifts('2f1:3')
        self.assertEqual({0x2f0: 0x2f0, 0x2f4: 0x2f1}, reference.codes(table, [0x2f0, 0x2f1, 0x2f2, 0x2f3, 0x2f4]))
        self.assertEqual([(0x2f0, 0), (0x2f1, 3)], compare.shift_table([(0x2f1, 0x2f4), (0x2f0, 0x2f0)]))
        with self.assertRaises(SystemExit): reference.parse_shifts('10:5,20:3')

    def test_layout_change_names_the_field(self):
        self.assertEqual(['before field 2: + u8'], compare.layout_change('u16 u8 u32', 'u16 u8 u8 u32'))
        self.assertEqual(['field 1: (u8 u8) -> (u8 u16)'], compare.layout_change('u16 (u8 u8)', 'u16 (u8 u16)'))

    def test_proposals_never_go_into_the_source(self):
        import report
        with self.assertRaises(SystemExit): report.write({}, {}, os.path.join(REPO, 'src', 'GameServer.Core'), REPO)

    def test_a_reference_is_written_the_same_twice(self):
        with tempfile.TemporaryDirectory() as folder:
            a, b = os.path.join(folder, 'a.json.gz'), os.path.join(folder, 'b.json.gz')
            reference.save({'cs': {'1': 2}}, a)
            reference.save({'cs': {'1': 2}}, b)
            with open(a, 'rb') as x, open(b, 'rb') as y: self.assertEqual(x.read(), y.read())


if __name__ == '__main__':
    unittest.main()
