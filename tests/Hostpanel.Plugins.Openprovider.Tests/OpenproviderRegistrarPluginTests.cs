using System.Net;
using Hostpanel.Plugins.Openprovider.Tests.Support;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Http;
using Hostpanel.Sdk.Plugins.Registrar;

namespace Hostpanel.Plugins.Openprovider.Tests;

public sealed class OpenproviderRegistrarPluginTests
{
    private const string DomainPath = "domains/1234567";

    [Fact]
    public async Task CheckAvailability_FreeDomain_IsAvailable()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Post, "domains/check", VendorReplies.CheckFree);

        var result = await PluginFixture.Create(server)
            .CheckAvailabilityAsync(new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com"), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        result.Value!.IsAvailable.Should().BeTrue();
        server.Requests.Single(r => r.Path == "domains/check").Authorization.Should().Be("Bearer " + VendorReplies.Token);
    }

    [Fact]
    public async Task CheckAvailability_Premium_CarriesPrice()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Post, "domains/check", VendorReplies.CheckPremium);

        var result = await PluginFixture.Create(server)
            .CheckAvailabilityAsync(new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com"), CancellationToken.None);

        result.Value!.Reason.Should().Be(RegistrarAvailabilityReason.Premium);
        result.Value.PremiumPrice.Should().Be(new RegistrarPremiumPrice("USD", 250.5m, null));
    }

    [Fact]
    public async Task CheckAvailability_Registered_IsNotAvailable()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Post, "domains/check", VendorReplies.CheckActive);

        var result = await PluginFixture.Create(server)
            .CheckAvailabilityAsync(new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com"), CancellationToken.None);

        result.Value!.IsAvailable.Should().BeFalse();
        result.Value.Reason.Should().Be(RegistrarAvailabilityReason.Registered);
    }

    [Fact]
    public async Task Register_NewDomain_CreatesHandleAndDomainOnce()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains", VendorReplies.DomainCreated);

        var result = await PluginFixture.Create(server).RegisterAsync(PluginFixture.Register(), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        result.Value.Should().Be(new RegistrarOrder("1234567", new DateTimeOffset(2027, 12, 2, 10, 0, 0, TimeSpan.Zero), false));
        server.Count(HttpMethod.Post, "customers").Should().Be(1, "the registrant serves as every role contact");
        server.Count(HttpMethod.Post, "domains").Should().Be(1);
        var order = server.Requests.Single(r => r.Method == HttpMethod.Post && r.Path == "domains").Body!;
        order.Should().Contain("\"owner_handle\":\"JD000001-US\"").And.Contain("\"period\":1").And.Contain("\"autorenew\":\"on\"");
    }

    [Fact]
    public async Task Register_VendorErrorCode_IsRefusalNotException()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains", VendorReplies.CreditTooLow, HttpStatusCode.BadRequest);

        var result = await PluginFixture.Create(server).RegisterAsync(PluginFixture.Register(), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Refused);
        result.Reason.Should().Be(RegistrarRefusalReason.InsufficientFunds);
        result.ToString().Should().NotContain("Credit is not enough");
    }

    [Fact]
    public async Task Register_TimeoutThenRetry_NeverRegistersTwice()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Get, "domains", VendorReplies.ListOne())
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .Hang(HttpMethod.Post, "domains");
        var plugin = PluginFixture.Create(server, TimeSpan.FromMilliseconds(200));

        // The order reaches the vendor but the answer never comes: the outcome is unknown, so the plugin throws and the
        // host keeps the order pending instead of reporting it registered.
        var first = () => plugin.RegisterAsync(PluginFixture.Register(), CancellationToken.None);
        (await first.Should().ThrowAsync<PluginHttpException>()).Which.Fault.Should().Be(PluginHttpFault.TimedOut);

        // The retry looks the domain up first, finds the first order and does not buy again.
        var retry = await plugin.RegisterAsync(PluginFixture.Register(), CancellationToken.None);

        retry.Outcome.Should().Be(PanelOperationOutcome.AlreadyApplied);
        retry.Value!.RegistrarRef.Should().Be("1234567");
        server.Count(HttpMethod.Post, "domains").Should().Be(1);
    }

    [Fact]
    public async Task Register_Twice_IsIdempotentByContract()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Get, "domains", VendorReplies.ListOne())
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains", VendorReplies.DomainCreated);

        await RegistrarContract.AssertRegisterIsIdempotentAsync(PluginFixture.Create(server), PluginFixture.Register());

        server.Count(HttpMethod.Post, "domains").Should().Be(1);
    }

    [Fact]
    public async Task Register_ServerError_ThrowsSoOrderStaysPending()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains", "<html>Bad gateway</html>", HttpStatusCode.BadGateway);

        var act = () => PluginFixture.Create(server).RegisterAsync(PluginFixture.Register(), CancellationToken.None);

        (await act.Should().ThrowAsync<Api.OpenproviderUnavailableException>()).Which.Message.Should().NotContain("Bad gateway");
    }

    [Fact]
    public async Task Transfer_WrongAuthCode_IsEppCodeInvalid()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains/transfer", VendorReplies.AuthCodeIncorrect, HttpStatusCode.BadRequest);
        var context = new RegistrarTransferContext(PluginFixture.Connection, "example.com", "wrong-code", false, PluginFixture.Contact);

        var result = await PluginFixture.Create(server).TransferAsync(context, CancellationToken.None);

        result.Reason.Should().Be(RegistrarRefusalReason.EppCodeInvalid);
    }

    [Fact]
    public async Task Transfer_Accepted_RequiresPolling()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains/transfer", VendorReplies.TransferRequested);
        var context = new RegistrarTransferContext(PluginFixture.Connection, "example.com", "Xy7!secret-epp", false, PluginFixture.Contact);

        var result = await PluginFixture.Create(server).TransferAsync(context, CancellationToken.None);

        result.Value.Should().Be(new RegistrarOrder("1234567", null, true));
        RegistrarContract.AssertHidesSecrets(context, "Xy7!secret-epp", PluginFixture.Password);
    }

    [Fact]
    public async Task Renew_ExpiryAlreadyExtended_IsAlreadyApplied()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain());
        var context = new RegistrarRenewContext(PluginFixture.Connection, PluginFixture.Domain, 1, new DateTimeOffset(2025, 12, 2, 0, 0, 0, TimeSpan.Zero));

        var result = await PluginFixture.Create(server).RenewAsync(context, CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.AlreadyApplied);
        server.Count(HttpMethod.Post, DomainPath + "/renew").Should().Be(0);
    }

    [Fact]
    public async Task Renew_Due_RenewsOnce()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Post, DomainPath + "/renew", VendorReplies.Renewed);
        var context = new RegistrarRenewContext(PluginFixture.Connection, PluginFixture.Domain, 1, new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero));

        var result = await PluginFixture.Create(server).RenewAsync(context, CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        server.Count(HttpMethod.Post, DomainPath + "/renew").Should().Be(1);
    }

    [Fact]
    public async Task SetNameservers_SameList_IsAlreadyApplied()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain());
        var context = new RegistrarNameserversContext(PluginFixture.Connection, PluginFixture.Domain, ["NS2.openprovider.be.", "ns1.openprovider.nl"]);

        var result = await PluginFixture.Create(server).SetNameserversAsync(context, CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.AlreadyApplied);
        server.Count(HttpMethod.Put, DomainPath).Should().Be(0);
    }

    [Fact]
    public async Task SetNameservers_InvalidHost_IsRefusedWithoutCall()
    {
        var server = new StubHttpServer();
        var context = new RegistrarNameserversContext(PluginFixture.Connection, PluginFixture.Domain, ["not a host"]);

        var result = await PluginFixture.Create(server).SetNameserversAsync(context, CancellationToken.None);

        result.Reason.Should().Be(RegistrarRefusalReason.NameserverInvalid);
        server.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task SetRegistrarLock_Changes_SendsLock()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Put, DomainPath, VendorReplies.DomainUpdated);

        var result = await PluginFixture.Create(server)
            .SetRegistrarLockAsync(new RegistrarFlagContext(PluginFixture.Connection, PluginFixture.Domain, true), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        server.Requests.Single(r => r.Method == HttpMethod.Put).Body.Should().Contain("\"is_locked\":true");
    }

    [Fact]
    public async Task GetEppCode_MasksTheCode()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, DomainPath + "/authcode", VendorReplies.AuthCode);

        var result = await PluginFixture.Create(server)
            .GetEppCodeAsync(new RegistrarDomainContext(PluginFixture.Connection, PluginFixture.Domain), CancellationToken.None);

        result.Value!.Code.Should().Be("Xy7!secret-epp");
        RegistrarContract.AssertHidesSecrets(result, "Xy7!secret-epp");
    }

    [Fact]
    public async Task GetContact_ReadsOwnerHandle()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer);

        var result = await PluginFixture.Create(server)
            .GetContactAsync(new RegistrarDomainContext(PluginFixture.Connection, PluginFixture.Domain), CancellationToken.None);

        result.Value.Should().Be(PluginFixture.Contact);
    }

    [Fact]
    public async Task SetContact_SameContact_IsAlreadyApplied()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer);

        var result = await PluginFixture.Create(server)
            .SetContactAsync(new RegistrarContactContext(PluginFixture.Connection, PluginFixture.Domain, PluginFixture.Contact), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.AlreadyApplied);
    }

    [Fact]
    public async Task SetContact_NewHolder_CreatesHandleForThisDomain()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Put, DomainPath, VendorReplies.DomainUpdated);
        var contact = PluginFixture.Contact with { FirstName = "Jane" };

        var result = await PluginFixture.Create(server)
            .SetContactAsync(new RegistrarContactContext(PluginFixture.Connection, PluginFixture.Domain, contact), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        server.Count(HttpMethod.Put, "customers/JD000001-US").Should().Be(0, "a handle is never renamed in place");
    }

    [Fact]
    public async Task GetDnsRecords_SkipsUnmanagedTypesAndUsesRelativeNames()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "dns/zones/example.com/records", VendorReplies.Records);

        var result = await PluginFixture.Create(server)
            .GetDnsRecordsAsync(new RegistrarDomainContext(PluginFixture.Connection, PluginFixture.Domain), CancellationToken.None);

        result.Value.Should().ContainSingle().Which.Should().Be(new RegistrarDnsRecord(null, RegistrarDnsRecordType.A, "www", "192.0.2.10", 3600, null));
    }

    [Fact]
    public async Task AddDnsRecord_Existing_IsAlreadyApplied()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "dns/zones/example.com/records", VendorReplies.Records);
        var record = new RegistrarDnsRecord(null, RegistrarDnsRecordType.A, "www", "192.0.2.10", 600, null);

        var result = await PluginFixture.Create(server)
            .AddDnsRecordAsync(new RegistrarDnsRecordContext(PluginFixture.Connection, PluginFixture.Domain, record), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.AlreadyApplied);
        server.Count(HttpMethod.Put, "dns/zones/example.com").Should().Be(0);
    }

    [Fact]
    public async Task DeleteDnsRecord_Gone_IsAlreadyApplied()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "dns/zones/example.com/records", VendorReplies.Records);
        var record = new RegistrarDnsRecord(null, RegistrarDnsRecordType.Txt, "@", "v=spf1 -all", 3600, null);

        var result = await PluginFixture.Create(server)
            .DeleteDnsRecordAsync(new RegistrarDnsRecordRemovalContext(PluginFixture.Connection, PluginFixture.Domain, record), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.AlreadyApplied);
    }

    [Fact]
    public async Task GetTldPricing_ReadsOneYearResellerPrices()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "tlds", VendorReplies.Tlds);

        var result = await PluginFixture.Create(server)
            .GetTldPricingAsync(new RegistrarPricingContext(PluginFixture.Connection), CancellationToken.None);

        var com = result.Value.Should().ContainSingle("an extension sold for two years at least is left out").Which;
        com.Tld.Should().Be("com");
        com.Currency.Should().Be("EUR");
        com.Register.Should().Equal(new Dictionary<int, decimal> { [1] = 8.25m });
        com.Renew.Should().Equal(new Dictionary<int, decimal> { [1] = 8.75m });
        com.Transfer.Should().Equal(new Dictionary<int, decimal> { [1] = 8.5m });
    }

    [Fact]
    public async Task GetWhois_DomainOfAccount_Answers()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListOne())
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer);

        await RegistrarContract.AssertWhoisAnswersAsync(
            PluginFixture.Create(server),
            new RegistrarWhoisContext(PluginFixture.Connection, "example.com"));
    }

    [Fact]
    public async Task UnknownDomain_IsNotFound()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.DomainNotInAccount, HttpStatusCode.NotFound)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty);

        await RegistrarContract.AssertUnknownDomainIsNotFoundAsync(
            PluginFixture.Create(server),
            new RegistrarDomainContext(PluginFixture.Connection, PluginFixture.Domain));
    }

    [Fact]
    public async Task ExpiredToken_LogsInAgainOnce()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Post, "domains/check", VendorReplies.TokenRefused, HttpStatusCode.Unauthorized)
            .On(HttpMethod.Post, "domains/check", VendorReplies.CheckFree);

        var result = await PluginFixture.Create(server)
            .CheckAvailabilityAsync(new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com"), CancellationToken.None);

        result.Value!.IsAvailable.Should().BeTrue();
        server.Count(HttpMethod.Post, "auth/login").Should().Be(2);
    }

    [Fact]
    public async Task TokenIsReusedBetweenCalls()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Post, "domains/check", VendorReplies.CheckFree);
        var plugin = PluginFixture.Create(server);
        var context = new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com");

        await plugin.CheckAvailabilityAsync(context, CancellationToken.None);
        await plugin.CheckAvailabilityAsync(context, CancellationToken.None);

        server.Count(HttpMethod.Post, "auth/login").Should().Be(1);
    }

    [Fact]
    public async Task WrongPassword_IsAccessDenied()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.LoginRefused, HttpStatusCode.BadRequest);

        var result = await PluginFixture.Create(server)
            .CheckAvailabilityAsync(new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com"), CancellationToken.None);

        result.Reason.Should().Be(RegistrarRefusalReason.AccessDenied);
    }

    [Fact]
    public async Task TestConnection_Answers()
    {
        var connected = new StubHttpServer().On(HttpMethod.Post, "auth/login", VendorReplies.Login);
        var refused = new StubHttpServer().On(HttpMethod.Post, "auth/login", VendorReplies.LoginRefused, HttpStatusCode.BadRequest);
        var down = new StubHttpServer().On(HttpMethod.Post, "auth/login", "oops", HttpStatusCode.ServiceUnavailable);
        var context = new RegistrarTestConnectionContext(PluginFixture.Connection);

        (await RegistrarContract.AssertTestConnectionAnswersAsync(PluginFixture.Create(connected), context)).Outcome.Should().Be(PanelConnectionOutcome.Connected);
        (await PluginFixture.Create(refused).TestConnectionAsync(context, CancellationToken.None)).Outcome.Should().Be(PanelConnectionOutcome.AuthenticationFailed);
        (await PluginFixture.Create(down).TestConnectionAsync(context, CancellationToken.None)).Outcome.Should().Be(PanelConnectionOutcome.Unreachable);
    }

    [Fact]
    public async Task TestConnection_Timeout_IsUnreachable()
    {
        var server = new StubHttpServer().Hang(HttpMethod.Post, "auth/login");

        var result = await PluginFixture.Create(server, TimeSpan.FromMilliseconds(200))
            .TestConnectionAsync(new RegistrarTestConnectionContext(PluginFixture.Connection), CancellationToken.None);

        result.Outcome.Should().Be(PanelConnectionOutcome.Unreachable);
    }

    [Theory]
    [InlineData(null, "secret", null, false)]
    [InlineData("user", null, null, false)]
    [InlineData("user", "secret", "http://api.openprovider.eu/v1/", false)]
    [InlineData("user", "secret", "https://user:pw@api.example.test/v1/", false)]
    [InlineData("user", "secret", null, true)]
    [InlineData("user", "secret", "https://api.openprovider.eu/v1/", true)]
    public async Task UnsafeOrMissingConfiguration_IsNotConfiguredAndSendsNothing(string? user, string? password, string? apiUrl, bool testMode)
    {
        var server = new StubHttpServer();
        var connection = new RegistrarConnection(user, password, apiUrl, null, testMode);

        var test = await PluginFixture.Create(server).TestConnectionAsync(new RegistrarTestConnectionContext(connection), CancellationToken.None);
        var register = await PluginFixture.Create(server).RegisterAsync(PluginFixture.Register() with { Connection = connection }, CancellationToken.None);

        test.Outcome.Should().Be(PanelConnectionOutcome.NotConfigured);
        register.Reason.Should().Be(RegistrarRefusalReason.AccessDenied);
        server.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task CredentialsAreSentOnlyInTheLoginBody()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Post, "domains/check", VendorReplies.CheckFree);

        var result = await PluginFixture.Create(server)
            .CheckAvailabilityAsync(new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com"), CancellationToken.None);

        server.Requests.Where(r => r.Path != "auth/login")
            .Should().OnlyContain(r => (r.Body ?? string.Empty).IndexOf(PluginFixture.Password, StringComparison.Ordinal) < 0
                && r.Query.IndexOf(PluginFixture.Password, StringComparison.Ordinal) < 0);
        RegistrarContract.AssertHidesSecrets(result, PluginFixture.Password, VendorReplies.Token);
        RegistrarContract.AssertHidesSecrets(PluginFixture.Connection, PluginFixture.Password);
    }

    /// <summary>A retry after the first order timed out reuses the handle the first attempt made instead of creating a duplicate.</summary>
    [Fact]
    public async Task Register_RetryWithExistingHandle_ReusesHandleAndCreatesNone()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Get, "customers", VendorReplies.CustomerListOne)
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer)
            .On(HttpMethod.Post, "domains", VendorReplies.DomainCreated);

        var result = await PluginFixture.Create(server).RegisterAsync(PluginFixture.Register(), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        server.Count(HttpMethod.Post, "customers").Should().Be(0, "the handle of the first attempt already holds this contact");
        server.Requests.Single(r => r.Method == HttpMethod.Post && r.Path == "domains").Body!
            .Should().Contain("\"owner_handle\":\"JD000001-US\"");
    }

    /// <summary>A listed handle with different details is never reused.</summary>
    [Fact]
    public async Task Register_ListedHandleOfAnotherHolder_CreatesNewHandle()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Get, "customers", VendorReplies.CustomerListOne)
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains", VendorReplies.DomainCreated);
        var context = new RegistrarRegisterContext(
            PluginFixture.Connection, "example.com", 1, false, true, [], PluginFixture.Contact with { FirstName = "Jane" });

        await PluginFixture.Create(server).RegisterAsync(context, CancellationToken.None);

        server.Count(HttpMethod.Post, "customers").Should().Be(1);
    }

    /// <summary>The host-parsed phone parts reach the vendor's phone object, whatever the free text says.</summary>
    [Fact]
    public async Task Register_ParsedPhone_IsSentAsCountryCodeAndSubscriber()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains", VendorReplies.DomainCreated);
        var contact = PluginFixture.Contact with { Phone = "010 123 456", PhoneNumber = RegistrarPhone.Create(374, "10123456") };
        var context = new RegistrarRegisterContext(PluginFixture.Connection, "example.com", 1, false, true, [], contact);

        var result = await PluginFixture.Create(server).RegisterAsync(context, CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        // Parsed, not matched as text: the JSON writer may escape "+" as +.
        using var body = System.Text.Json.JsonDocument.Parse(
            server.Requests.First(r => r.Method == HttpMethod.Post && r.Path == "customers").Body!);
        var phone = body.RootElement.GetProperty("phone");
        phone.GetProperty("country_code").GetString().Should().Be("+374");
        phone.GetProperty("subscriber_number").GetString().Should().Be("10123456");
    }

    /// <summary>A retried transfer finds the domain already in the account and neither transfers nor creates handles again.</summary>
    [Fact]
    public async Task Transfer_Retry_FindsExistingDomainAndSendsNothing()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListOne("REQ"));
        var context = new RegistrarTransferContext(PluginFixture.Connection, "example.com", "Xy7!secret-epp", false, PluginFixture.Contact);

        var result = await PluginFixture.Create(server).TransferAsync(context, CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.AlreadyApplied);
        server.Count(HttpMethod.Post, "domains/transfer").Should().Be(0);
        server.Count(HttpMethod.Post, "customers").Should().Be(0);
    }

    /// <summary>The authorization code travels only in the transfer body's <c>auth_code</c>, never in a query or a result.</summary>
    [Fact]
    public async Task Transfer_AuthCode_IsSentOnlyAsAuthCodeInTheBody()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains/transfer", VendorReplies.AuthCodeIncorrect, HttpStatusCode.BadRequest);
        var context = new RegistrarTransferContext(PluginFixture.Connection, "example.com", "Xy7!secret-epp", false, PluginFixture.Contact);

        var result = await PluginFixture.Create(server).TransferAsync(context, CancellationToken.None);

        server.Requests.Single(r => r.Path == "domains/transfer").Body!.Should().Contain("\"auth_code\":\"Xy7!secret-epp\"");
        server.Requests.Where(r => r.Path != "domains/transfer")
            .Should().OnlyContain(r => (r.Body ?? string.Empty).IndexOf("Xy7!secret-epp", StringComparison.Ordinal) < 0
                && r.Query.IndexOf("Xy7!secret-epp", StringComparison.Ordinal) < 0);
        RegistrarContract.AssertHidesSecrets(result, "Xy7!secret-epp", PluginFixture.Password, VendorReplies.Token);
    }

    /// <summary>A blank authorization code is refused before any call reaches the vendor.</summary>
    [Fact]
    public async Task Transfer_BlankAuthCode_IsRefusedWithoutCall()
    {
        var server = new StubHttpServer();
        var context = new RegistrarTransferContext(PluginFixture.Connection, "example.com", "  ", false, PluginFixture.Contact);

        var result = await PluginFixture.Create(server).TransferAsync(context, CancellationToken.None);

        result.Reason.Should().Be(RegistrarRefusalReason.EppCodeInvalid);
        server.Requests.Should().BeEmpty();
    }

    /// <summary>A failed login never puts the password or the vendor's text in the refusal.</summary>
    [Fact]
    public async Task Login_Failure_DoesNotLeakPasswordOrVendorText()
    {
        var server = new StubHttpServer().On(HttpMethod.Post, "auth/login", VendorReplies.LoginRefused, HttpStatusCode.Unauthorized);

        var result = await PluginFixture.Create(server)
            .CheckAvailabilityAsync(new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com"), CancellationToken.None);

        result.Reason.Should().Be(RegistrarRefusalReason.AccessDenied);
        RegistrarContract.AssertHidesSecrets(result, PluginFixture.Password, "Invalid password specified");
    }

    /// <summary>A contact change points the domain at a handle that already holds the new contact instead of creating one.</summary>
    [Fact]
    public async Task SetContact_MatchingHandleExists_ReusesItAndCreatesNone()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer)
            .On(HttpMethod.Get, "customers", VendorReplies.CustomerListOther)
            .On(HttpMethod.Get, "customers/JA000002-US", VendorReplies.CustomerJane)
            .On(HttpMethod.Put, DomainPath, VendorReplies.DomainUpdated);
        var contact = PluginFixture.Contact with { FirstName = "Jane" };

        var result = await PluginFixture.Create(server)
            .SetContactAsync(new RegistrarContactContext(PluginFixture.Connection, PluginFixture.Domain, contact), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        server.Count(HttpMethod.Post, "customers").Should().Be(0, "a handle with exactly this contact already exists");
        server.Requests.Single(r => r.Method == HttpMethod.Put && r.Path == DomainPath).Body!
            .Should().Contain("\"owner_handle\":\"JA000002-US\"");
    }

    /// <summary>A listed handle whose stored details differ is not reused by a contact change; a new handle is created.</summary>
    [Fact]
    public async Task SetContact_ListedHandleDiffers_CreatesNewHandle()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, DomainPath, VendorReplies.Domain())
            .On(HttpMethod.Get, "customers/JD000001-US", VendorReplies.Customer)
            .On(HttpMethod.Get, "customers", VendorReplies.CustomerListOther)
            .On(HttpMethod.Get, "customers/JA000002-US", VendorReplies.CustomerJane)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Put, DomainPath, VendorReplies.DomainUpdated);
        var contact = PluginFixture.Contact with { FirstName = "Janet" };

        var result = await PluginFixture.Create(server)
            .SetContactAsync(new RegistrarContactContext(PluginFixture.Connection, PluginFixture.Domain, contact), CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        server.Count(HttpMethod.Post, "customers").Should().Be(1);
    }

    /// <summary>The transfer sends the years the host asked for as the documented <c>period</c> and <c>unit</c>, and no auto renewal value the host never chose.</summary>
    [Fact]
    public async Task Transfer_SendsPeriodAndUnitButNoAutoRenew()
    {
        var server = new StubHttpServer()
            .On(HttpMethod.Post, "auth/login", VendorReplies.Login)
            .On(HttpMethod.Get, "domains", VendorReplies.ListEmpty)
            .On(HttpMethod.Post, "customers", VendorReplies.CustomerCreated)
            .On(HttpMethod.Post, "domains/transfer", VendorReplies.TransferRequested);
        var context = new RegistrarTransferContext(PluginFixture.Connection, "example.com", "Xy7!secret-epp", false, PluginFixture.Contact)
        {
            Years = 2,
        };

        var result = await PluginFixture.Create(server).TransferAsync(context, CancellationToken.None);

        result.Outcome.Should().Be(PanelOperationOutcome.Succeeded);
        var body = server.Requests.Single(r => r.Path == "domains/transfer").Body!;
        body.Should().Contain("\"period\":2").And.Contain("\"unit\":\"y\"").And.NotContain("autorenew");
    }

    /// <summary>A transfer period outside one to ten years is refused before any call reaches the vendor.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task Transfer_YearsOutOfRange_IsRefusedWithoutCall(int years)
    {
        var server = new StubHttpServer();
        var context = new RegistrarTransferContext(PluginFixture.Connection, "example.com", "Xy7!secret-epp", false, PluginFixture.Contact)
        {
            Years = years,
        };

        var result = await PluginFixture.Create(server).TransferAsync(context, CancellationToken.None);

        result.Reason.Should().Be(RegistrarRefusalReason.Other);
        server.Requests.Should().BeEmpty();
    }

    /// <summary>Calls of one account that start together while no token is held log in once and share the token.</summary>
    [Fact]
    public async Task ConcurrentCalls_LogInOnce()
    {
        var server = new StubHttpServer()
            .OnSlow(HttpMethod.Post, "auth/login", VendorReplies.Login, TimeSpan.FromMilliseconds(200))
            .On(HttpMethod.Post, "domains/check", VendorReplies.CheckFree);
        var plugin = PluginFixture.Create(server);
        var context = new RegistrarAvailabilityContext(PluginFixture.Connection, "example.com");

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => plugin.CheckAvailabilityAsync(context, CancellationToken.None))));

        results.Should().OnlyContain(result => result.Outcome == PanelOperationOutcome.Succeeded);
        server.Count(HttpMethod.Post, "auth/login").Should().Be(1);
        server.Count(HttpMethod.Post, "domains/check").Should().Be(8);
    }
}
