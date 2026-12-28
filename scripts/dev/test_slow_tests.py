import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import slow_tests

SOURCE = '''public class Outer
{
    [Fact]
    public void Quick() { }

    [Theory]
    [InlineData(1)]
    public void Long(int level)
    {
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Once_long() { }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Not_run() { }

    public class Inner
    {
        [Fact]
        public async Task Long() { }
    }
}
'''


class SlowTests(unittest.TestCase):
    def test_marks_follow_the_results(self):
        took = {('Outer', 'Quick'): 0.1, ('Outer', 'Long'): 5.0, ('Outer', 'Once_long'): 4.9, ('Inner', 'Long'): 60.0}
        text, slow, fast = slow_tests.bring_in_line(SOURCE, took, 5)
        self.assertEqual({'Outer.Long', 'Inner.Long'}, {n for _, n in slow})
        self.assertEqual(['Outer.Once_long'], [n for _, n in fast])
        self.assertIn('    [Theory]\n    [Trait("Speed", "Slow")]\n    [InlineData(1)]', text)
        self.assertIn('        [Fact]\n        [Trait("Speed", "Slow")]\n        public async Task Long', text)
        self.assertIn('    [Fact]\n    public void Once_long', text)
        self.assertIn('    [Trait("Speed", "Slow")]\n    public void Not_run', text)
        self.assertEqual((text, [], []), slow_tests.bring_in_line(text, took, 5))

    def test_a_method_takes_the_time_of_its_longest_case(self):
        with tempfile.TemporaryDirectory() as folder:
            with open(os.path.join(folder, 'a.trx'), 'w', encoding='utf-8') as f:
                f.write('<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>'
                        '<UnitTestResult testName="N.Outer.Long(level: 1)" duration="00:00:02.5" />'
                        '<UnitTestResult testName="N.Outer.Long(level: 20)" duration="00:01:02.5" />'
                        '<UnitTestResult testName="N.Outer+Inner.Long" duration="00:00:01" /></Results></TestRun>')
            self.assertEqual({('Outer', 'Long'): 62.5, ('Inner', 'Long'): 1.0}, slow_tests.durations([folder]))


if __name__ == '__main__':
    unittest.main()
