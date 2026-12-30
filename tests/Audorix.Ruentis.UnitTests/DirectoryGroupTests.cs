using System.Text.Json;
using Audorix.Ruentis.Application.DirectorySync;
using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 165: what directories send about groups, and who gets or loses what.</summary>
public sealed class DirectoryGroupTests
{
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid Sales = Guid.NewGuid();
    private static readonly Guid Leads = Guid.NewGuid();
    private static readonly Guid AccessGroup = Guid.NewGuid();
    private static readonly Workspace Office = Workspace.Create(Guid.NewGuid(), OrganizationId, "Office", DateTimeOffset.UtcNow);
    private static readonly DirectoryAccess Administrator = new(DirectoryAccessKind.Administrator, OrganizationId);
    private static readonly DirectoryAccess InOffice = new(DirectoryAccessKind.Workspace, Office.Id);
    private static readonly DirectoryAccess RunsOffice = new(DirectoryAccessKind.WorkspaceAdministrator, Office.Id);
    private static readonly DirectoryAccess InAccessGroup = new(DirectoryAccessKind.AccessGroup, AccessGroup);

    private static readonly Dictionary<Guid, DirectoryRule> Rules = new()
    {
        [Sales] = new(false, AccessGroup, [new(Office.Id, false)]),
        [Leads] = new(true, null, [new(Office.Id, true)]),
    };

    private static DirectoryMemberAccess Member(OrganizationRole role, WorkspaceRole? office, bool inAccessGroup, DirectoryAccess[] given, params Guid[] groups)
    {
        var member = OrganizationMember.Join(Guid.NewGuid(), OrganizationId, User, role, DateTimeOffset.UtcNow);
        return new DirectoryMemberAccess(
            member, office is { } r ? [WorkspaceMember.Join(Guid.NewGuid(), Office, member, r, DateTimeOffset.UtcNow)] : [],
            inAccessGroup ? new HashSet<Guid> { AccessGroup } : [], given.Select(a => DirectoryGrant.Create(OrganizationId, User, a)).ToList(), groups.ToHashSet());
    }

    private static string Plan(DirectoryMemberAccess member) => string.Join(' ', DirectoryAccessPlan.For(member, Rules).Select(c => (c.Give ? "+" : "-") + c.Access.Kind));

    [Fact]
    public void People_get_what_all_their_groups_give()
    {
        Assert.Equal("+AccessGroup +Workspace", Plan(Member(OrganizationRole.Member, null, false, [], Sales)));
        Assert.Equal(
            ["+AccessGroup", "+Administrator", "+Workspace", "+WorkspaceAdministrator"],
            Plan(Member(OrganizationRole.Member, null, false, [], Sales, Leads)).Split(' ').Order(StringComparer.Ordinal));
        Assert.Equal("+WorkspaceAdministrator", Plan(Member(OrganizationRole.Administrator, WorkspaceRole.Member, false, [], Leads)));
        Assert.Empty(Plan(Member(OrganizationRole.Member, null, false, [], Guid.NewGuid())));
    }

    [Fact]
    public void Only_what_the_directory_gave_is_taken_back()
    {
        Assert.Empty(Plan(Member(OrganizationRole.Administrator, WorkspaceRole.Administrator, true, [])));
        Assert.Equal("-WorkspaceAdministrator -Workspace -AccessGroup -Administrator",
            Plan(Member(OrganizationRole.Administrator, WorkspaceRole.Administrator, true, [Administrator, InOffice, RunsOffice, InAccessGroup])));

        // Another group still gives the workspace.
        Assert.Equal("-WorkspaceAdministrator -Administrator",
            Plan(Member(OrganizationRole.Administrator, WorkspaceRole.Administrator, true, [Administrator, InOffice, RunsOffice, InAccessGroup], Sales)));

        // Taken away by hand meanwhile: given again while in the group, and nothing to take back afterwards.
        Assert.Equal("+Workspace", Plan(Member(OrganizationRole.Member, null, true, [InOffice, InAccessGroup], Sales)));
        Assert.Empty(Plan(Member(OrganizationRole.Member, null, false, [InOffice, InAccessGroup])));
    }

    [Fact]
    public void Owners_stay_owners()
    {
        Assert.Equal("+Workspace +WorkspaceAdministrator", Plan(Member(OrganizationRole.Owner, null, false, [], Leads)));
        Assert.Empty(Plan(Member(OrganizationRole.Owner, null, false, [Administrator])));
    }

    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();

    private static ScimGroupChanges Patch(string operations) => ScimGroupReader.ReadChanges(JsonDocument.Parse($$"""{"Operations":{{operations}}}""").RootElement);

    [Fact]
    public void Members_come_and_go_the_way_Entra_ID_and_Okta_say_it()
    {
        var entra = Patch($$"""
            [{"op":"Add","path":"members","value":[{"$ref":null,"value":"{{A}}"},{"$ref":null,"value":"{{B}}"}]},
             {"op":"Remove","path":"members","value":[{"$ref":null,"value":"{{B}}"},{"value":"{{C}}"},{"value":"gone"}]},{"op":"Replace","path":"displayName","value":"Sales"}]
            """);
        Assert.Equal(("Sales", false, false), (entra.DisplayName, entra.ReplacesMembers, entra.SetsExternalId));
        Assert.Equal([A], entra.Added);
        Assert.Equal(new[] { B, C }.Order(), entra.Removed.Order());

        var okta = Patch($$"""[{"op":"remove","path":"members[value eq \"{{A}}\"]"},{"op":"replace","value":{"id":"x","displayName":"Sales team"} }]""");
        Assert.Equal(("Sales team", A), (okta.DisplayName, Assert.Single(okta.Removed)));

        var all = Patch($$"""[{"op":"add","path":"members","value":[{"value":"{{A}}"}]},{"op":"replace","path":"members","value":[{"value":"{{B}}"}]}]""");
        Assert.True(all.ReplacesMembers);
        Assert.Equal([B], all.Added);
        Assert.True(Patch("""[{"op":"remove","path":"members"}]""") is { ReplacesMembers: true, Added.Count: 0 });
    }

    [Fact]
    public void A_whole_group_empties_only_when_it_says_so()
    {
        static ScimGroupChanges Read(string json) => ScimGroupReader.ReadGroup(JsonDocument.Parse(json).RootElement);
        Assert.False(Read("""{"displayName":"Sales"}""").ReplacesMembers);
        Assert.True(Read("""{"displayName":"Sales","members":[]}""").ReplacesMembers);
        foreach (var wrong in new[] { "{}", "[]", """{"displayName":null}""", """{"displayName":"x","members":[{"value":"nobody"}]}""", """{"displayName":"x","members":[{}]}""" })
        {
            Assert.Equal(400, Assert.Throws<ScimException>(() => Read(wrong)).Status);
        }

        Assert.Equal(400, Assert.Throws<ScimException>(() => Patch("""[{"op":"remove"}]""")).Status);
    }

    [Fact]
    public void Groups_are_found_by_name_id_and_member()
    {
        Assert.Equal(new ScimGroupFilter(NormalizedName: "SALES"), ScimGroupFilter.Parse("displayName eq \"Sales\""));
        Assert.Equal(new ScimGroupFilter(Id: A, MemberId: B), ScimGroupFilter.Parse($"id eq \"{A}\" and members eq \"{B}\""));
        Assert.True(ScimGroupFilter.Parse("id eq \"x\"").Nothing);
        Assert.Throws<ScimException>(() => ScimGroupFilter.Parse("userName eq \"x\""));
    }
}
