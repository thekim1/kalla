---
id: K-22
status: done
order: 520
waits-on: []
area: ci
wave: "Issue triage (user, 2026-12-12)"
---

# K-22 Tests of a host whose start must fail read the start's own error (#1201) (#1496)

- **Do:** three tests expect a host's start to fail on its options validation and sometimes get
  `ObjectDisposedException: IServiceProvider` instead (#1201: six sightings in CI, most under load; #1444 and #1484 are
  joined into it): `TariffTests.The_server_does_not_start_without_an_authority` and `…_with_an_invalid_tariff_file`
  (`tests/Kalla.Mcp.Kommun.Tests/TariffTests.cs`) and
  `AdminOptionsAddressTests.A_set_address_is_kept_and_one_that_is_not_a_url_still_refuses_the_start`
  (`tests/Kalla.AdminApi.Tests/AdminOptionsAddressTests.cs`). Find the cause first: reproduce with `verify-local.sh
  --repeat` under load, or show from `WebApplicationFactory`'s source how a failed start can leave a disposed provider
  behind the exception the test reads. Then fix it in one shared place (a TestKit helper that starts the host and
  returns the start's own exception, or validating the options without a host where the test is only about the options),
  and use it in the three tests and in any other test of a failed start the search finds.
- **Paths:** `tests/Kalla.TestKit/**`, `tests/Kalla.Mcp.Kommun.Tests/**`, `tests/Kalla.AdminApi.Tests/**`; no product
  code unless the cause is in it (then listed in the pull request).
- **Done when:** the cause is named with its evidence (a failing repeat's output, or the framework's code path); the
  changed classes pass 20 repeats with load beside them (`--repeat 20 --class … --beside Kalla.AdminApi.Tests --jobs
  2`), where the rule asks for 10, because the failure is rare; a negative proof that each test still fails when the
  validation is removed. Closes #1201.
- **Waits on:** nothing.
- **Read:** #1201 with its sightings; [`../../proposals/flaky-tests.md`](../../proposals/flaky-tests.md);
  `docs/develop/local-development.md` (*Build and test*, the repeat commands).
