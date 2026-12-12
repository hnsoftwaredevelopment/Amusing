import os
import tempfile
import time
import unittest
from pathlib import Path

from retention_cleanup import cleanup_test_mail, request_sql


class RetentionCleanupTests(unittest.TestCase):
    def test_preview_uses_read_only_transaction_and_same_filters(self):
        preview = request_sql(False)
        changes = request_sql(True)
        self.assertIn("START TRANSACTION READ ONLY", preview)
        self.assertNotIn("DELETE FROM", preview)
        for condition in ("expires_at <= @cutoff",
                          "actor_type = 'choir_person'",
                          "accepted_at IS NULL AND cancelled_at IS NULL"):
            self.assertEqual(preview.count(condition), changes.count(condition))
            self.assertIn(condition, changes)
        self.assertNotIn("mijn_audit_log", changes)
        self.assertNotIn("mijn_inschrijfmail", changes)

    def test_only_old_regular_eml_files_are_candidates(self):
        with tempfile.TemporaryDirectory() as root:
            directory = Path(root) / "mail"
            directory.mkdir()
            now = int(time.time())
            cutoff = now - 14 * 24 * 60 * 60
            for name, modified in (("older.eml", cutoff - 1), ("boundary.eml", cutoff),
                                   ("new.eml", cutoff + 1), ("other.txt", cutoff - 1),
                                   ("in-progress.eml.tmp", cutoff - 1)):
                path = directory / name
                path.touch()
                os.utime(path, (modified, modified))
            nested = directory / "subdir.eml"
            nested.mkdir()
            nested_file = nested / "old.eml"
            nested_file.touch()
            os.utime(nested_file, (cutoff - 1, cutoff - 1))

            self.assertEqual(cleanup_test_mail(directory, cutoff, execute=False), 2)
            self.assertTrue((directory / "boundary.eml").exists())
            self.assertEqual(cleanup_test_mail(directory, cutoff, execute=True), 2)
            self.assertEqual(cleanup_test_mail(directory, cutoff, execute=True), 0)
            self.assertEqual({p.name for p in directory.iterdir()},
                             {"new.eml", "other.txt", "in-progress.eml.tmp", "subdir.eml"})
            self.assertTrue(nested_file.exists())


if __name__ == "__main__":
    unittest.main()
