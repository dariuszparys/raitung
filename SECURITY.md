# Security policy

Raitung reads XML and PDF documents that often come from outside your organization. Treat a flaw that lets
such a document cause harm as a security issue, for example:

- XML external entity resolution, or reading files or URLs while an invoice or a rule set is loaded;
- excessive memory or CPU use, or a hang, caused by a small input.

A wrong validation result is a bug, not a vulnerability; report it as an issue.

## Handling inputs and build artifacts

Treat XML, PDFs, supporting documents, filenames and links as untrusted. Keep DTDs and external
resolution disabled. Avoid opening attachments or fetching referenced resources automatically.
Use [upload and XML limits](docs/reading-invoices.md#limit-an-incoming-upload) and budget for
PDF decoding, model construction and concurrency separately. Keep invoice bytes, validation
reports, payment details and calculation traces out of shared logs.

Use trusted [rules and schemas](docs/validation-rule-sources.md) and the existing checksum checks.
Review changes to exact package pins, Actions, validator JARs, images and licenses. Record image
digests for repeatable comparisons. Keep temporary package feeds and downloaded rules out of Git.
Build and test without production credentials. Leave publication credentials in the release workflow.

## Supported versions

Only the latest published version receives fixes. See the [versioning and support policy](docs/versioning.md)
for guidance on upgrading.

## Report a vulnerability

Report vulnerabilities privately through GitHub:
[report a vulnerability for Raitung](https://github.com/dariuszparys/raitung/security/advisories/new).
Don't open a public issue for a vulnerability.

Include:

- the package and version;
- a minimal input that shows the problem, with all personal and business data replaced;
- what you expected and what happened.

You get a reply in the advisory. When a fix is published, the advisory is made public and credits you unless you
ask otherwise.
