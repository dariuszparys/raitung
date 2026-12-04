# Security policy

Rechnungswerk reads XML and PDF documents that often come from outside your organization. Treat a flaw that lets
such a document cause harm as a security issue, for example:

- XML external entity resolution, or reading files or URLs while an invoice or a rule set is loaded;
- excessive memory or CPU use, or a hang, caused by a small input.

A wrong validation result is a bug, not a vulnerability; report it as an issue.

## Supported versions

Only the latest published version receives fixes. Rechnungswerk is a prerelease; fixes ship in a new prerelease
version.

## Report a vulnerability

Report vulnerabilities privately through GitHub:
[report a vulnerability for Rechnungswerk](https://github.com/dariuszparys/rechnungswerk/security/advisories/new).
Don't open a public issue for a vulnerability.

Include:

- the package and version;
- a minimal input that shows the problem, with all personal and business data replaced;
- what you expected and what happened.

You get a reply in the advisory. When a fix is published, the advisory is made public and credits you unless you
ask otherwise.
