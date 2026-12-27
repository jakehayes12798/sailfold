import unittest

from shard_filter import shard_filter

LISTING = """Test run for Sailfold.Tests.dll
The following Tests are available:
    Sailfold.Tests.BigTests.One
    Sailfold.Tests.BigTests.Two
    Sailfold.Tests.BigTests.Three(value: "a.b")
    Sailfold.Tests.BigTestsExtra.One
    Sailfold.Tests.SmallTests.One
"""


class ShardFilterTests(unittest.TestCase):
    def test_every_class_is_in_exactly_one_shard(self):
        terms = [t for i in (1, 2) for t in shard_filter(LISTING, i, 2).split("|")]
        self.assertEqual(
            sorted(terms),
            [f"FullyQualifiedName~Sailfold.Tests.{c}." for c in ("BigTests", "BigTestsExtra", "SmallTests")],
        )

    def test_largest_class_gets_its_own_shard(self):
        self.assertEqual(shard_filter(LISTING, 1, 2), "FullyQualifiedName~Sailfold.Tests.BigTests.")

    def test_empty_listing_is_refused(self):
        with self.assertRaisesRegex(ValueError, "Found 0 test classes"):
            shard_filter("", 1, 3)

    def test_shard_outside_the_matrix_is_refused(self):
        with self.assertRaisesRegex(ValueError, "outside 1 to 3"):
            shard_filter(LISTING, 4, 3)


if __name__ == "__main__":
    unittest.main()
