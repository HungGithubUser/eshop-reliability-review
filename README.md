# Sample reliability review: dotnet/eShop messaging

This is a public sample of a fixed-price **message-processing reliability review** for .NET systems,
where each finding has at least one failing test. (For F3 the test shows a missing setting, not a lost message.) The system reviewed is Microsoft's open-source reference app
[dotnet/eShop](https://github.com/dotnet/eShop) (MIT), at commit `f75cb1d` (2026-11-30).

- **[REPORT.md](REPORT.md)** is the deliverable, as a client would receive it: a summary table, one section per finding, and a "checked and fine" list.
- **[tests/](tests/)** holds the proof: one or more failing tests per finding, run against eShop's own code.

eShop is a reference application, and one of the gaps (F1) is acknowledged in its own comments. This sample
shows the method. It is my own project, made with AI tools. Microsoft did not order it, and it is not a criticism of the eShop team.
The findings and tests were shared with the eShop team in [dotnet/eShop#1134](https://github.com/dotnet/eShop/issues/1134).
On 25 December 2026, `f75cb1d` was still the newest commit on eShop's main branch, and the eShop team had not replied.
[Pull request #1138](https://github.com/dotnet/eShop/pull/1138), by an outside contributor, proposes fixes for all four. It is not merged.

The same review for your system: [message-processing reliability review](https://hunggithubuser.github.io/reliable-backend/review.html). Write-up of these findings: [Four ways a .NET RabbitMQ app loses or duplicates messages](https://hunggithubuser.github.io/reliable-backend/blog/eshop-messaging-reliability-review.html).

## Findings at a glance

| # | Finding | Severity |
|---|---|---|
| F1 | A message whose handler fails is acknowledged and deleted | High |
| F2 | The outbox never re-sends an event whose first publish did not complete | High |
| F3 | "Published" is recorded before the broker confirms it has the message | Medium |
| F4 | A redelivered "order paid" message reduces stock twice | Medium |

## Run the tests

Requirements: .NET SDK 11 (eShop targets `net11.0`). No Docker, RabbitMQ or PostgreSQL is needed.

```
dotnet test --solution SampleReview.slnx
```

Expected result: **10 tests, 7 failed, 3 passed.** The run ends with "Failed!" and exit code 2: that is the result this sample is meant to show. Last run: 25 December 2026, SDK 11.0.101, from a new clone in a Linux container.

- The 7 failing tests are named `F1_...` to `F4_...`. Red means the finding is present in the eShop code.
- To check a fix, copy the changed eShop files over `tests/eshop-src/`. F1 and F3 turn green without other changes. F4 does too, but a fix that adds a table needs that table in the stand-in `CatalogContext`.
  The two F2 tests ask eShop's only query for unsent events. A fix that adds a second query or a relay leaves them red until you point them at the new code.
- `Control_...` tests (2) check that the test setup itself works: a successful message is acked, and an event saved with its transaction is published and marked.
- `Checked_MessageWithoutTraceHeaders` (1) is a suspicion that turned out to be handled. It is listed under "Checked and fine" in the report.

The recorded output of the run behind the report is in [test-output.txt](test-output.txt).

No .NET 11 SDK? The same run in Docker:

```
docker run --rm mcr.microsoft.com/dotnet/sdk:11.0 bash -c "git clone -q https://github.com/HungGithubUser/eshop-reliability-review /w && cd /w && dotnet test --solution SampleReview.slnx"
```

If your machine blocks running freshly built `.exe` files (application control), `dotnet test` cannot start the
test app. Build, then run the test assembly through `dotnet` instead (this is how `test-output.txt` was produced):

```
dotnet build SampleReview.slnx
dotnet exec tests/EShop.ReliabilityTests/bin/Debug/net11.0/EShop.ReliabilityTests.dll
```

## How the tests work

- `tests/eshop-src/` contains the eShop files needed, **copied unchanged**: `RabbitMQEventBus`, the integration event log (outbox),
  the event bus abstractions, and a few Catalog.API classes. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the exact list.
- The RabbitMQ client's `IConnection` and `IChannel` interfaces are replaced by NSubstitute fakes. The tests can then see exactly what
  eShop's event bus does on the broker: ack or nack, which channel options it asks for, which events it subscribes to.
- The outbox and the Catalog handler run on in-memory SQLite through EF Core, instead of PostgreSQL. The code under test only uses
  relational EF Core features (transactions, `UseTransaction`), and no PostgreSQL-specific SQL. The tests do not show anything that depends on PostgreSQL itself.
- A small stand-in `CatalogContext` (in `tests/EShop.ReliabilityTests/StandIns/`) replaces eShop's, so the copied Catalog files compile unchanged.

What the fakes cannot show: broker-side behaviour such as an actual restart losing an unconfirmed message. For those, the report
describes the scenario from the RabbitMQ protocol, and the test proves the precondition in eShop's code (for example, that publisher
confirms are off).

## Layout

```
REPORT.md                         the review
README.md                         this file
test-output.txt                   recorded test run
SampleReview.slnx
tests/
  EShop.ReliabilityTests/         the proof tests (written for this sample)
  eshop-src/                      eShop files, copied unchanged, plus project files written for this sample
THIRD-PARTY-NOTICES.md
LICENSE                           MIT, for the code written for this sample
```

## License

- Code and documents written for this sample: MIT, see [LICENSE](LICENSE).
- Files under `tests/eshop-src/` (except the `.csproj` files): Copyright (c) .NET Foundation and Contributors, MIT License,
  see [tests/eshop-src/LICENSE](tests/eshop-src/LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
