from unittest import TestCase, main

from verify_api28_instrumentation import CLASS, TESTS, verify


def record(name, code, clazz=CLASS):
    return [
        f"INSTRUMENTATION_STATUS: class={clazz}",
        "INSTRUMENTATION_STATUS: stream=",
        f"INSTRUMENTATION_STATUS: test={name}",
        f"INSTRUMENTATION_STATUS_CODE: {code}",
    ]


def passed():
    return [line for n in TESTS for c in (1, 0) for line in record(n, c)] + ["INSTRUMENTATION_CODE: -1"]


class Api28InstrumentationReceipt(TestCase):
    def test_exact_results(self):
        verify(passed())

    def test_success_without_exact_cases_is_not_success(self):
        for receipt in ([], ["OK (3 tests)", "INSTRUMENTATION_CODE: -1"], passed()[8:], passed()[:-1]):
            with self.assertRaises(ValueError):
                verify(receipt)

    def test_wrong_and_duplicate_identities(self):
        for receipt in (
            record(TESTS[0], 1, "wrong.class") + passed(),
            record(TESTS[0], 1) + passed(),
            record(TESTS[0], 0) + passed(),
            record("not_expected", 1) + passed(),
        ):
            with self.assertRaises(ValueError):
                verify(receipt)

    def test_failure_skip_and_abort(self):
        for code in (-4, -3, -2, -1):
            with self.assertRaises(ValueError):
                verify(record(TESTS[0], 1) + record(TESTS[0], code) + passed())
        for line in ("INSTRUMENTATION_FAILED: failed", "INSTRUMENTATION_RESULT: shortMsg=crash"):
            with self.assertRaises(ValueError):
                verify(passed() + [line])


if __name__ == "__main__":
    main()
