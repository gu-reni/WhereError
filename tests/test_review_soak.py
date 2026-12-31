import contextlib
import io
import unittest
from datetime import datetime, timedelta

from ReviewSoak import review, ROLES


class SoakReview(unittest.TestCase):
    def setUp(self):
        self.rows = []
        for i in range(480):
            stamp = (datetime(2026, 12, 31, 18) + timedelta(minutes=i)).isoformat()
            for role in ROLES:
                self.rows.append(dict(At=stamp, Round=str(i+1), Role=role,
                                      UptimeMin=str(i+5), CPU=".03", MiB="50",
                                      Handles=str(400+i%30), WriteKiB="123",
                                      AgeSec="3", Healthy="True"))

    def test_complete_and_partial(self):
        with contextlib.redirect_stdout(io.StringIO()) as log:
            self.assertTrue(review(self.rows))
            self.assertFalse(review(self.rows[:-3]))
        self.assertIn("largest step down 29.00", log.getvalue())
        self.assertIn("median change +0.00", log.getvalue())

    def test_invalid(self):
        for key, value in dict(At="2026-12-31T18:00:00", Round="1", Role=ROLES[1],
                               UptimeMin="0", CPU="nan", MiB="-1", Handles="-1",
                               WriteKiB="-1", AgeSec="70", Healthy="False").items():
            broken = self.rows.copy()
            broken[3] = dict(broken[3], **{key: value})
            with self.subTest(key=key), self.assertRaises(ValueError):
                review(broken)
        with self.assertRaises(ValueError):
            review(self.rows[:-1])
        for r in self.rows[3:6]:
            r["At"] = "2026-12-31T18:03:00"
        with self.assertRaises(ValueError):
            review(self.rows)


if __name__ == "__main__":
    unittest.main()
