using Kalla.Domain.Entities;
using Kalla.Pipelines.Sources;

namespace Kalla.Pipelines.Tests;

/// <summary>
/// A platform admin's approval of a closed source and the hosts it reserves (Decisions "Sources that need a sign-in"): when it holds, for
/// what, and who may ask which host, by the forms a host can be written in.
/// </summary>
public sealed class HostReservationsTests
{
    private static readonly DateTimeOffset At = new(2026, 3, 1, 9, 30, 0, TimeSpan.Zero);
    private static readonly Guid Closed = Guid.NewGuid();
    private static readonly Guid Open = Guid.NewGuid();

    private const string Staff = """{"startUrls":["https://staff.example/"]}""";

    private static SourceApproval Approval(params string[] hosts) => new(hosts, SourceMethods.ServerAddress, SourceReaders.Everyone, SourceApprovalTerms.EndOf(At), At.AddDays(-10), null);

    /// <summary>Marked closed at <see cref="At"/>, and approved by nobody.</summary>
    private static SourceApproval Never { get; } = new([], null, null, null, At, null);

    private static ClosedSourceRow Row(string settings = Staff, SourceApproval? approval = null, string[]? reserved = null, Guid? id = null, bool deleted = false,
        string readers = SourceReaders.Everyone)
    {
        approval ??= Approval([.. SourceHosts.Of(settings)]);
        return new ClosedSourceRow(id ?? Closed, settings, readers, approval, reserved ?? approval.Hosts, deleted);
    }

    [Fact]
    public void An_approval_holds_for_twelve_months_and_the_content_answers_for_ninety_days_more()
    {
        var approval = Approval("staff.example");
        var until = new DateTimeOffset(2027, 3, 1, 9, 30, 0, TimeSpan.Zero);
        approval.Until.ShouldBe(until);
        string State(DateTimeOffset now) => approval.State(Staff, SourceReaders.Everyone, now);

        State(At).ShouldBe(SourceApprovalStates.Approved);
        State(until.AddTicks(-1)).ShouldBe(SourceApprovalStates.Approved);
        State(until).ShouldBe(SourceApprovalStates.Ended);
        State(until.AddDays(90).AddTicks(-1)).ShouldBe(SourceApprovalStates.Ended);
        State(until.AddDays(90)).ShouldBe(SourceApprovalStates.Withheld);
        // Ended early is as run out, from that moment.
        (approval with { Until = At.AddDays(3) }).State(Staff, SourceReaders.Everyone, At.AddDays(3)).ShouldBe(SourceApprovalStates.Ended);
        // 29 February has no day a year later.
        SourceApprovalTerms.EndOf(new DateTimeOffset(2028, 2, 29, 0, 0, 0, TimeSpan.Zero)).ShouldBe(new DateTimeOffset(2029, 2, 28, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void The_content_leaves_the_answers_by_one_rule_ninety_days_after_the_mark_or_the_end_or_when_it_is_taken_out()
    {
        string State(SourceApproval approval, DateTimeOffset now) => approval.State(Staff, SourceReaders.Everyone, now);
        SourceApprovalTerms.WithheldFrom(null, null, null).ShouldBeNull(); // an open source has no such day

        // Never approved: from the mark.
        Never.WithheldFrom.ShouldBe(At.AddDays(90));
        State(Never, At.AddDays(90).AddTicks(-1)).ShouldBe(SourceApprovalStates.Waiting);
        State(Never, At.AddDays(90)).ShouldBe(SourceApprovalStates.Withheld);

        // Approved once: from the approval's end, whenever the source was marked.
        var until = SourceApprovalTerms.EndOf(At);
        Approval("staff.example").WithheldFrom.ShouldBe(until.AddDays(90));
        (Approval("staff.example") with { ClosedAt = At.AddYears(-3) }).WithheldFrom.ShouldBe(until.AddDays(90));

        // Taken out: from that moment, in each state it can be chosen in.
        foreach (var approval in new[] { Never with { WithheldAt = At.AddDays(3) }, Approval("staff.example") with { Until = At.AddDays(3), WithheldAt = At.AddDays(3) }, Approval("staff.example") with { Until = At, WithheldAt = At.AddDays(3) } })
        {
            approval.WithheldFrom.ShouldBe(At.AddDays(3));
            approval.IsWithheld(At.AddDays(3).AddTicks(-1)).ShouldBeFalse();
            State(approval, At.AddDays(3)).ShouldBe(SourceApprovalStates.Withheld);
        }
    }

    [Fact]
    public void An_approval_holds_for_what_it_was_given_for_and_never_given_there_is_none()
    {
        var two = """{"startUrls":["https://staff.example/"],"extraHosts":["files.example"]}""";
        string State(SourceApproval approval, string settings, string? readers = SourceReaders.Everyone) => approval.State(settings, readers, At);

        State(Never, Staff).ShouldBe(SourceApprovalStates.Waiting);
        State(Approval("staff.example"), two).ShouldBe(SourceApprovalStates.Changed); // another host
        Approval("staff.example").Uncovered(two).ShouldBe(["files.example"]);
        State(Approval("files.example", "staff.example"), Staff).ShouldBe(SourceApprovalStates.Approved); // one taken out
        State(Approval("staff.example"), Staff, "some").ShouldBe(SourceApprovalStates.Changed); // other readers
        State(Approval("staff.example") with { Method = "header" }, Staff).ShouldBe(SourceApprovalStates.Changed); // another way in
        // The page patterns that take in another site's pages count, as the crawler reads them.
        State(Approval("staff.example"), """{"startUrls":["https://staff.example/"],"include":["pay.example/**"]}""").ShouldBe(SourceApprovalStates.Changed);
    }

    [Theory]
    [InlineData("staff.example", true)]
    [InlineData("STAFF.Example", true)]
    [InlineData("staff.example.", true)]
    [InlineData("www.staff.example", true)]
    [InlineData("WWW.staff.example.", true)]
    [InlineData("old.staff.example", false)]
    [InlineData("www.old.staff.example", false)]
    [InlineData("staff.example.org", false)]
    [InlineData("notstaff.example", false)]
    [InlineData("räksmörgås.example", true)]
    [InlineData("xn--rksmrgs-5wao1o.example", true)]
    [InlineData("RÄKSMÖRGÅS.example", true)]
    [InlineData("min_sidå.example", true)]
    [InlineData("MIN_SIDÅ.example", true)]
    [InlineData("xn--min_sid-kxa.example", true)]
    [InlineData("www.min_sidå.example", true)]
    [InlineData("a_b.example", true)]
    [InlineData("min_sida.example", false)]
    [InlineData("10.1.2.3", true)]
    [InlineData("[::ffff:10.1.2.3]", true)]
    [InlineData("[2001:db8:0:0::1]", true)]
    [InlineData("[2001:db8::2]", false)]
    public void A_reserved_host_is_the_same_in_every_form_and_no_other_name(string host, bool reserved)
    {
        var settings = """{"startUrls":["https://staff.example:8443/","https://räksmörgås.example/","https://min_sidå.example/","https://A_b.example/","http://10.1.2.3/","http://[2001:DB8::1]/"]}""";
        var reservations = new HostReservations([Row(settings)]);

        reservations.IsReserved(host).ShouldBe(reserved);
        reservations.Refusal(host, Asker.Source(Open, false), page: true, At).ShouldBe(reserved ? HostRefusals.Reserved : null);
        reservations.Refusal(host, Asker.NoSource, page: false, At).ShouldBe(reserved ? HostRefusals.Reserved : null);
        // As an address names it: any scheme, any port, and the ways to write an IPv4 address.
        SourceHosts.HostOf(new Uri($"http://{host}:8080/x")).ShouldBe(SourceHosts.OfAddresses([$"https://{host}/"])[0]);
        reservations.Refusal(SourceHosts.HostOf(new Uri($"http://{host}:8080/x")), Asker.NoSource, page: true, At).ShouldBe(reserved ? HostRefusals.Reserved : null);
    }

    [Fact]
    public void An_ipv4_address_is_one_host_however_it_is_written()
    {
        var reservations = new HostReservations([Row("""{"startUrls":["http://10.1.2.3/"]}""")]);
        foreach (var address in new[] { "http://167838211/", "http://0x0a010203/", "http://0x0a.1.2.3/", "http://10.1.515/" })
        {
            reservations.Refusal(SourceHosts.HostOf(new Uri(address)), Asker.NoSource, page: true, At).ShouldBe(HostRefusals.Reserved, address);
        }
    }

    [Fact]
    public void A_www_name_is_reserved_with_the_name_without_it_and_one_of_a_top_level_domain_is_a_name_of_its_own()
    {
        var reservations = new HostReservations([Row("""{"startUrls":["https://www.staff.example/","https://www.example/"]}""")]);

        reservations.IsReserved("staff.example").ShouldBeTrue();
        reservations.IsReserved("www.staff.example").ShouldBeTrue();
        reservations.IsReserved("www.example").ShouldBeTrue();
        reservations.IsReserved("example").ShouldBeFalse();
    }

    [Fact]
    public void Only_a_source_approved_for_the_host_may_ask_it()
    {
        var other = Guid.NewGuid();
        var waiting = Guid.NewGuid();
        var pay = """{"startUrls":["https://pay.example/"]}""";
        var reservations = new HostReservations(
        [
            Row(), Row(pay, id: other), Row(id: waiting, approval: Never),
        ]);
        string? Refusal(string host, Asker asker, bool page = true, DateTimeOffset? now = null) => reservations.Refusal(host, asker, page, now ?? At);

        Refusal("staff.example", Asker.Source(Closed, true)).ShouldBeNull();
        Refusal("www.staff.example", Asker.Source(Closed, true)).ShouldBeNull();
        // Its approval speaks also when the caller's row said open: the reading knows the source.
        Refusal("staff.example", Asker.Source(Closed, false)).ShouldBeNull();
        Refusal("staff.example", Asker.Source(other, true)).ShouldBe(HostRefusals.Reserved);
        Refusal("staff.example", Asker.Source(Open, false)).ShouldBe(HostRefusals.Reserved);
        Refusal("staff.example", Asker.NoSource).ShouldBe(HostRefusals.Reserved);

        // A closed source that waits, or that the reading doesn't know yet, asks nothing, open hosts and robots.txt among them.
        foreach (var asker in new[] { Asker.Source(waiting, true), Asker.Source(Guid.NewGuid(), true) })
        {
            Refusal("staff.example", asker).ShouldBe(HostRefusals.NotApproved);
            Refusal("open.example", asker).ShouldBe(HostRefusals.NotApproved);
            Refusal("open.example", asker, page: false).ShouldBe(HostRefusals.NotApproved);
        }

        // An approved one takes pages from its own hosts alone; what they embed may come from an open host, not from another's.
        Refusal("open.example", Asker.Source(Closed, true)).ShouldBe(HostRefusals.NotApproved);
        Refusal("open.example", Asker.Source(Closed, true), page: false).ShouldBeNull();
        Refusal("pay.example", Asker.Source(Closed, true), page: false).ShouldBe(HostRefusals.Reserved);

        Refusal("open.example", Asker.Source(Open, false)).ShouldBeNull();
        Refusal("open.example", Asker.NoSource).ShouldBeNull();
    }

    [Fact]
    public void An_ended_approval_stops_its_own_source_at_the_moment_and_frees_the_host_for_nobody()
    {
        var reservations = new HostReservations([Row()]);
        var until = SourceApprovalTerms.EndOf(At);

        reservations.MayFetch(Closed, until.AddTicks(-1)).ShouldBeTrue();
        reservations.Refusal("staff.example", Asker.Source(Closed, true), page: true, until.AddTicks(-1)).ShouldBeNull();
        reservations.MayFetch(Closed, until).ShouldBeFalse();
        reservations.Refusal("staff.example", Asker.Source(Closed, true), page: true, until).ShouldBe(HostRefusals.NotApproved);
        reservations.Refusal("staff.example", Asker.Source(Open, false), page: true, until.AddYears(5)).ShouldBe(HostRefusals.Reserved);

        // Deleted, or a host taken out: still nobody's until nothing of it is left, and not the source's own either.
        var deleted = new HostReservations([Row(deleted: true)]);
        deleted.MayFetch(Closed, At).ShouldBeFalse();
        deleted.Refusal("staff.example", Asker.Source(Open, false), page: true, At).ShouldBe(HostRefusals.Reserved);
        var narrowed = new HostReservations([Row(approval: Approval("staff.example"), reserved: ["pay.example", "staff.example"])]);
        narrowed.Refusal("pay.example", Asker.Source(Closed, true), page: true, At).ShouldBe(HostRefusals.Reserved);
        narrowed.Refusal("pay.example", Asker.NoSource, page: true, At).ShouldBe(HostRefusals.Reserved);
    }

    [Fact]
    public void A_source_is_told_which_of_its_hosts_it_skips()
    {
        var reservations = new HostReservations([Row()]);
        var settings = """{"startUrls":["https://open.example/","https://www.staff.example/"]}""";

        reservations.Skipped(settings, Open, At).ShouldBe(["www.staff.example"]);
        reservations.Skipped(Staff, Closed, At).ShouldBeEmpty();
        reservations.Skipped(Staff, Closed, SourceApprovalTerms.EndOf(At)).ShouldBeEmpty(); // it waits for its own approval, which its page says
        HostReservations.None.Skipped(settings, Open, At).ShouldBeEmpty();
        reservations.HoldersOf("www.staff.example").ShouldBe([Closed]);
        reservations.HoldersOf("open.example").ShouldBeEmpty();
    }
}
