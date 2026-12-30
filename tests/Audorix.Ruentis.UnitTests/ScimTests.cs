using System.Text.Json;
using Audorix.Ruentis.Application.DirectorySync;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 164: what directories send, as they send it.</summary>
public sealed class ScimTests
{
    private static readonly DirectoryPersonValues Known = new()
    {
        UserName = "ada@acme.example", ExternalId = "x-1", Email = "ada@acme.example", DisplayName = "Ada Byron", GivenName = "Ada", FamilyName = "Byron",
    };

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static ScimPerson Patch(string operations) => ScimReader.ReadChanges(Parse($$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":{{operations}}}"""), Known);

    [Fact]
    public void A_person_from_Entra_ID_is_read_with_its_nulls_and_unknown_fields()
    {
        var person = ScimReader.ReadPerson(Parse("""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],
             "externalId":"ada","userName":"ada.l@tenant.example","active":true,"addresses":null,"displayName":"Ada Lovelace",
             "emails":[{"type":"home","value":"ada@home.example"},{"type":"work","value":"ada@acme.example","primary":true}],
             "meta":{"resourceType":"User"},"name":{"familyName":"Lovelace","givenName":"Ada"},"title":null,
             "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"R&D"}}
            """));
        Assert.Equal(new ScimPerson(new DirectoryPersonValues
        {
            UserName = "ada.l@tenant.example", ExternalId = "ada", Email = "ada@acme.example", DisplayName = "Ada Lovelace", GivenName = "Ada", FamilyName = "Lovelace",
        }, true), person);
        Assert.Equal(("ada@acme.example", "Ada Lovelace"), (person.Values.Address, person.Values.Name));
    }

    [Theory]
    [InlineData("""[{"op":"Replace","path":"active","value":"False"}]""")]
    [InlineData("""[{"op":"replace","path":"active","value":false}]""")]
    [InlineData("""[{"op":"replace","value":{"active":false}}]""")]
    [InlineData("""[{"op":"replace","path":"urn:ietf:params:scim:schemas:core:2.0:User:active","value":false}]""")]
    public void Every_way_to_switch_a_person_off_is_understood(string operations)
    {
        var changes = Patch(operations);
        Assert.False(changes.Active);
        Assert.Equal(Known, changes.Values);
    }

    [Fact]
    public void Changes_come_with_paths_dotted_names_or_whole_objects()
    {
        Assert.Equal(
            new ScimPerson(Known with { DisplayName = "Ada Lovelace", FamilyName = "Lovelace", Email = "ada.lovelace@acme.example" }, null),
            Patch("""
                [{"op":"Replace","path":"displayName","value":"Ada Lovelace"},{"op":"Add","path":"name.familyName","value":"Lovelace"},
                 {"op":"Replace","path":"emails[type eq \"work\"].value","value":"ada.lovelace@acme.example"},
                 {"op":"Add","path":"emails[type eq \"home\"].value","value":"ada@home.example"},
                 {"op":"Add","path":"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department","value":"R&D"}]
                """));
        Assert.Equal(Known with { FamilyName = "Lovelace", GivenName = "Augusta" },
            Patch("""[{"op":"replace","value":{"name.familyName":"Lovelace","name":{"givenName":"Augusta"}}}]""").Values);
        Assert.Equal(Known with { ExternalId = null, GivenName = null, FamilyName = null },
            Patch("""[{"op":"Remove","path":"externalId"},{"op":"remove","path":"name"}]""").Values);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"op":"move","path":"displayName","value":"x"}]""")]
    [InlineData("""[{"op":"remove"}]""")]
    [InlineData("""[{"op":"replace","value":"x"}]""")]
    [InlineData("""[{"op":"replace","path":"active","value":"perhaps"}]""")]
    [InlineData("""[{"op":"replace","path":"displayName","value":{"a":1}}]""")]
    [InlineData("""["x"]""")]
    public void What_cannot_be_understood_is_refused(string operations) =>
        Assert.Equal(400, Assert.Throws<ScimException>(() => Patch(operations)).Status);

    [Fact]
    public void A_person_without_a_name_is_called_by_the_address_and_the_user_name_can_be_the_address()
    {
        var values = new DirectoryPersonValues { UserName = "grace@acme.example" };
        Assert.Equal(("grace@acme.example", "grace"), (values.Address, values.Name));
        Assert.Null(new DirectoryPersonValues { UserName = "grace" }.Address);
        Assert.Throws<DomainRuleException>(() => DirectoryPerson.Create(Guid.NewGuid(), Guid.NewGuid(), new DirectoryPersonValues(), DateTimeOffset.UtcNow));
        Assert.Throws<DomainRuleException>(() => DirectoryPerson.Create(Guid.NewGuid(), Guid.NewGuid(), values with { DisplayName = new string('x', 257) }, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Filters_compare_and_combine()
    {
        var id = Guid.NewGuid();
        Assert.Equal(new ScimFilter(), ScimFilter.Parse(" "));
        Assert.Equal(new ScimFilter(NormalizedUserName: "ADA@ACME.EXAMPLE"), ScimFilter.Parse("userName eq \"ada@acme.example\""));
        Assert.Equal(new ScimFilter(ExternalId: "a \"b\" and c"), ScimFilter.Parse("externalId Eq \"a \\\"b\\\" and c\""));
        Assert.Equal(new ScimFilter(ExternalId: "jyoung"), ScimFilter.Parse("externalId eq jyoung"));
        Assert.Equal(new ScimFilter(NormalizedEmail: "A@B.EXAMPLE", Id: id), ScimFilter.Parse($"emails[type eq \"work\"].value eq \"a@b.example\" and id eq \"{id}\""));
        Assert.True(ScimFilter.Parse("id eq \"unknown\"").Nobody);
        Assert.True(ScimFilter.Parse("userName eq \"a\" and userName eq \"b\"").Nobody);
        foreach (var wrong in new[] { "userName sw \"a\"", "title eq \"x\"", "userName eq \"a\" or userName eq \"b\"", "userName eq \"a\" and", "userName eq", "(", new string('a', 1001) })
        {
            Assert.Equal("invalidFilter", Assert.Throws<ScimException>(() => ScimFilter.Parse(wrong)).ScimType);
        }
    }
}
