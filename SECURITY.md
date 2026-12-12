# Security policy

## Reporting a vulnerability

Please report a security problem privately, not in a public issue. Either:

- email <service@alsoasked.com>, or
- use GitHub's private vulnerability reporting, where the repository has it turned on (the "Report a vulnerability"
  button on the repository's Security tab).

Tell us what you found, how to reproduce it, and which version or commit it affects.

## What happens next

- We acknowledge your report within 3 working days.
- We send you our assessment within 10 working days.
- We aim to fix the problem and disclose it within 90 days of your report, and we agree the disclosure date with you.

## Supported versions

Only the latest major version gets fixes. Version 1 targets the AlsoAsked API v1.1; this policy was last checked
against the API's changelog on 2026-12-09.

Semantic versioning applies from 1.0.0: a breaking change is a new major. Dropping a runtime that has reached its end
of life is a minor release; .NET 10 is dropped after 2028-11-14, and .NET Framework 4.7.2 when Microsoft ends its
support for it.

A public name is deprecated only in a minor release, with `[Obsolete]` and a Deprecated entry in the CHANGELOG that
names the replacement. It is removed only in a later major, at least six months after the deprecation.

## Verifying a release

Releases carry a GitHub build attestation. NuGet.org signs a package again when it is published, so check the package
file attached to the GitHub release, not the one downloaded from nuget.org, with `gh attestation verify` (gh 2.102.0
or later):

```sh
gh attestation verify AlsoAsked.1.0.0.nupkg \
  --repo AlsoAsked/also-asked-dotnet \
  --signer-workflow AlsoAsked/also-asked-dotnet/.github/workflows/release.yml \
  --source-ref refs/tags/v1.0.0
```

Use the file and tag of the release you downloaded; `--source-ref` makes a package built from a branch or a rehearsal
run fail the check.

Builds run on AlsoAsked's own runners, so `--deny-self-hosted-runners` rejects them. The same-bytes check in the
release run compares the package on nuget.org with the attested build.

## Your API key in error text

The SDK never puts your API key in an error message, a `ToString()` or a log line. If the server, a proxy or a
firewall page quotes the key in a response, the SDK replaces it with `[redacted]` in the error message and in
`BodyExcerpt`. It can't scrub text it doesn't build, but the `ToString()` of every SDK exception, its cause chain
included, replaces the key with `[redacted]` (for a key of 8 characters or more), so an exception thrown by your own
`HttpClient` handler (a `DelegatingHandler` that quotes the request headers, say) can't put the key in a log through
it. The text of that inner exception, read directly (`InnerException.Message`), is yours and is not scrubbed, so keep
the key out of your handlers' exception text.
