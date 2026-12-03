using Hostpanel.Plugins.Openprovider.Api;
using Hostpanel.Plugins.Openprovider.Contacts;
using Hostpanel.Plugins.Openprovider.Domains;
using Hostpanel.Sdk.Plugins.Registrar;
using Hostpanel.Plugins.Openprovider.Tests.Support;

namespace Hostpanel.Plugins.Openprovider.Tests;

public sealed class MappingTests
{
    [Theory]
    [InlineData("example.com", "example", "com")]
    [InlineData("Example.CO.uk.", "example", "co.uk")]
    [InlineData("bücher.de", "xn--bcher-kva", "de")]
    public void DomainName_Splits(string value, string name, string extension)
    {
        DomainName.Parse(value).Should().Be(new DomainName(name, extension));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("com")]
    [InlineData("-bad.com")]
    [InlineData("bad..com")]
    [InlineData("a b.com")]
    public void DomainName_RefusesInvalid(string? value)
    {
        DomainName.Parse(value).Should().BeNull();
    }

    [Theory]
    [InlineData("+1.5555551234", "+1", "5555551234")]
    [InlineData("+31.20 123-4567", "+31", "201234567")]
    public void PhoneNumber_ReadsEppForm(string value, string countryCode, string subscriber)
    {
        PhoneNumber.Parse(value).Should().Be(new PhoneNumber(countryCode, subscriber));
    }

    /// <summary>The host-parsed parts win over the free text.</summary>
    [Fact]
    public void PhoneNumber_PrefersHostParsedParts()
    {
        var contact = PluginFixture.Contact with { Phone = "not a number", PhoneNumber = RegistrarPhone.Create(374, "10123456") };

        PhoneNumber.From(contact).Should().Be(new PhoneNumber("+374", "10123456"));
        ContactMapper.IsValid(contact).Should().BeTrue();
    }

    [Theory]
    [InlineData("5555551234")]
    [InlineData("+15555551234")]
    [InlineData("+1.12")]
    public void PhoneNumber_RefusesAmbiguous(string value)
    {
        PhoneNumber.Parse(value).Should().BeNull();
    }

    [Fact]
    public void Endpoint_DefaultsToLiveHttps()
    {
        var credentials = OpenproviderEndpoint.Resolve(new RegistrarConnection("user", "secret", null, null, false));

        credentials!.BaseUri.Should().Be(OpenproviderEndpoint.LiveBaseUri);
    }

    [Fact]
    public void Endpoint_TestModeUsesTheSavedSandbox()
    {
        var credentials = OpenproviderEndpoint.Resolve(new RegistrarConnection("user", "secret", "https://sandbox.example.test/v1", "203.0.113.5", true));

        credentials!.BaseUri.Should().Be(new Uri("https://sandbox.example.test/v1/"));
        credentials.ClientIp.Should().Be("203.0.113.5");
    }

    [Fact]
    public void Endpoint_RefusesAClientIpThatIsNotAnAddress()
    {
        OpenproviderEndpoint.Resolve(new RegistrarConnection("user", "secret", null, "not-an-ip", false)).Should().BeNull();
    }

    [Fact]
    public void Credentials_PrintMasked()
    {
        var credentials = OpenproviderEndpoint.Resolve(new RegistrarConnection("user@example.com", "S3cret!", null, null, false))!;

        RegistrarContract.AssertHidesSecrets(credentials, "user@example.com", "S3cret!");
        RegistrarContract.AssertHidesSecrets(new OpenproviderToken("token-value", DateTimeOffset.UnixEpoch), "token-value");
    }

    [Fact]
    public void ContactMapper_RefusesInvalidContact()
    {
        var contact = new RegistrarContact("John", "Doe", null, "not-an-email", "+1.5555551234", "1 Main St", null, "Springfield", "IL", "62701", "US");

        ContactMapper.IsValid(contact).Should().BeFalse();
        ContactMapper.IsValid(contact with { Email = "john@example.com" }).Should().BeTrue();
        ContactMapper.IsValid(contact with { Email = "john@example.com", Country = "USA" }).Should().BeFalse();
    }
}
