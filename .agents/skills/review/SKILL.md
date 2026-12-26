---
name: review
description: Independently review a Raitung change for invoice semantics, security, API compatibility, test gaps and affected PDF consumers.
---

Read AGENTS.md, SECURITY.md and docs/versioning.md. Resolve the exact base and head. Review the
merge-base diff with tests and generated evidence. Label working edits separately. Check XML bytes,
decimal precision, signs, rounding, optional and repeated fields, error surfaces and import losses.
Trace validation scenarios to docs/standards-compatibility.md and their pinned artifacts. Keep XSD,
business rules, conversion, visible consistency and PDF/A verdicts separate.

Check package boundaries against eng/test_packages.py, public signatures, AOT, parser budgets and
untrusted inputs. Require a synthetic regression for changed results. Use the local verify skill and
the upgrade criteria before suggesting any engine comparison.

For a change in library behavior, name a plausible wrong implementation that would still pass the
checks. Try it in a scratch copy, and ask for a test that rejects it if the checks pass.

Report prioritized findings with location, reproducer, caller impact and missing evidence.
Recheck the exact head after fixes, including CI, live rules and outstanding approvals.
Keep the report private unless posting is authorized.
