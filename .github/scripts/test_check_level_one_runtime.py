"""Regression tests for the Level 1 runtime release gate."""

import contextlib
import io
import unittest

from check_level_one_runtime import (
    ADDITIONAL_CASES,
    NATIVE_CASES,
    RELEASE_BLOCKERS,
    evaluate,
)


class RuntimeGateTests(unittest.TestCase):
    def setUp(self):
        cases = NATIVE_CASES + RELEASE_BLOCKERS + ADDITIONAL_CASES
        self.assertEqual(len(cases), len(set(cases)))
        self.jobs = [{"name": name, "conclusion": "success"} for name in cases]

    def run_gate(self, jobs):
        with contextlib.redirect_stdout(io.StringIO()) as output:
            success = evaluate(jobs)
        return success, output.getvalue()

    def test_all_required_cases_pass(self):
        success, output = self.run_gate(self.jobs)
        self.assertTrue(success)
        self.assertIn("Level 1 runtime release gate: PASS", output)

    def test_required_case_not_successful(self):
        for name in (NATIVE_CASES[0], RELEASE_BLOCKERS[0]):
            for conclusion in ("failure", "cancelled", "skipped", None):
                with self.subTest(name=name, conclusion=conclusion):
                    jobs = [
                        dict(job, conclusion=conclusion) if job["name"] == name else job
                        for job in self.jobs
                    ]
                    success, output = self.run_gate(jobs)
                    self.assertFalse(success)
                    self.assertIn("Level 1 runtime release gate: FAIL", output)

    def test_missing_required_case(self):
        for name in (NATIVE_CASES[0], RELEASE_BLOCKERS[0]):
            with self.subTest(name=name):
                success, output = self.run_gate(
                    [job for job in self.jobs if job["name"] != name]
                )
                self.assertFalse(success)
                self.assertIn(f"| {name} | missing |", output)

    def test_duplicate_required_case(self):
        for name in (NATIVE_CASES[0], RELEASE_BLOCKERS[0]):
            with self.subTest(name=name):
                success, output = self.run_gate(
                    self.jobs + [{"name": name, "conclusion": "success"}]
                )
                self.assertFalse(success)
                self.assertIn(f"| {name} | duplicate |", output)

    def test_additional_failures_remain_visible(self):
        jobs = [
            dict(job, conclusion="failure") if job["name"] in ADDITIONAL_CASES else job
            for job in self.jobs
        ]
        success, output = self.run_gate(jobs)
        self.assertTrue(success)
        for name in ADDITIONAL_CASES:
            self.assertIn(f"| {name} | failure |", output)


if __name__ == "__main__":
    unittest.main()
