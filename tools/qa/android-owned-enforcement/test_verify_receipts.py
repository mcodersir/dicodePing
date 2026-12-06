import unittest

from verify_receipts import LOCKDOWN_CLEANUP, LOCKDOWN_PROOF, SPLIT_CLASS, SPLIT_METHOD
from verify_receipts import parse_lockdown, parse_split


class OwnedEvidenceParserTest(unittest.TestCase):
    def split(self, result="0"):
        block = (
            f"INSTRUMENTATION_STATUS: class={SPLIT_CLASS}\n"
            f"INSTRUMENTATION_STATUS: test={SPLIT_METHOD}\n"
            "INSTRUMENTATION_STATUS: current=1\nINSTRUMENTATION_STATUS: numtests=1\n"
        )
        return block + "INSTRUMENTATION_STATUS_CODE: 1\n" + block + (
            f"INSTRUMENTATION_STATUS_CODE: {result}\nINSTRUMENTATION_CODE: -1\n"
        )

    def test_exact_case_and_teardown_required(self):
        parse_split(self.split())
        parse_lockdown(f"{LOCKDOWN_PROOF}\n{LOCKDOWN_CLEANUP}\n")
        for log in (LOCKDOWN_PROOF, LOCKDOWN_CLEANUP, LOCKDOWN_PROOF + "\nNOT VERIFIED\n" + LOCKDOWN_CLEANUP):
            with self.assertRaises(ValueError):
                parse_lockdown(log)

    def test_skipped_failed_duplicate_wrong_or_missing_case_is_not_success(self):
        ok = self.split()
        failures = [
            self.split("-3"), self.split("-4"), self.split("-2"), self.split("-1"),
            ok + ok, ok.replace(SPLIT_METHOD, "someOtherCase"), ok.replace("numtests=1", "numtests=2"),
            ok.replace("INSTRUMENTATION_CODE: -1\n", ""), "INSTRUMENTATION_CODE: -1\n",
        ]
        for log in failures:
            with self.subTest(log=log), self.assertRaises(ValueError):
                parse_split(log)


if __name__ == "__main__":
    unittest.main()
