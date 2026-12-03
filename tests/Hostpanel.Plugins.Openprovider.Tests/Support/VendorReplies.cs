namespace Hostpanel.Plugins.Openprovider.Tests.Support;

/// <summary>
/// Reply bodies shaped exactly as the vendor's Swagger 2.0 reference (https://docs.openprovider.com/swagger.json) defines
/// them: the envelope <c>{ code, desc, data, warnings, maintenance }</c> and the members of <c>authLoginResponse</c>,
/// <c>domainCheckDomainResponse</c>, <c>domainCreateDomainResponse</c>, <c>domainTransferDomainResponse</c>,
/// <c>domainListDomainsResponse</c>, <c>domainGetDomainResponse</c>, <c>domainRenewDomainResponse</c>,
/// <c>authcodeGetAuthCodeResponse</c>, <c>customerCreateCustomerResponse</c>, <c>customerGetCustomerResponse</c>,
/// <c>recordListZoneRecordsResponse</c> and <c>tldListTldsResponse</c>. The error codes are those of the vendor's
/// "API Error Codes" page. The token is the masked example of the vendor's getting started guide.
/// </summary>
internal static class VendorReplies
{
    /// <summary>The token the stub hands out.</summary>
    internal const string Token = "6f6d86377bc0000feb75cea76d8e8b";

    /// <summary>The domain id the stub uses.</summary>
    internal const int DomainId = 1234567;

    /// <summary>A successful login.</summary>
    internal const string Login = """{"code":0,"desc":"","data":{"token":"6f6d86377bc0000feb75cea76d8e8b","reseller_id":100001}}""";

    /// <summary>A login with a wrong password (code 10004).</summary>
    internal const string LoginRefused = """{"code":10004,"desc":"Invalid password specified","data":null}""";

    /// <summary>A token that is no longer valid (code 196).</summary>
    internal const string TokenRefused = """{"code":196,"desc":"Authentication/Authorization Failed","data":null}""";

    /// <summary>A check of a free domain.</summary>
    internal const string CheckFree = """{"code":0,"desc":"","data":{"results":[{"domain":"example.com","status":"free","is_premium":false}]}}""";

    /// <summary>A check of a free premium domain.</summary>
    internal const string CheckPremium = """{"code":0,"desc":"","data":{"results":[{"domain":"example.com","status":"free","is_premium":true,"premium":{"currency":"USD","price":{"create":250.5}}}]}}""";

    /// <summary>A check of a registered domain.</summary>
    internal const string CheckActive = """{"code":0,"desc":"","data":{"results":[{"domain":"example.com","status":"active","reason":"Domain exists","is_premium":false}]}}""";

    /// <summary>A domain listing with no result.</summary>
    internal const string ListEmpty = """{"code":0,"desc":"","data":{"results":[],"total":0}}""";

    /// <summary>A customer listing with the handle of an earlier attempt.</summary>
    internal const string CustomerListOne = """{"code":0,"desc":"","data":{"results":[{"handle":"JD000001-US"}],"total":1}}""";

    /// <summary>The customer search that lists handle JA000002-US.</summary>
    internal const string CustomerListOther = """{"code":0,"desc":"","data":{"results":[{"handle":"JA000002-US"}],"total":1}}""";

    /// <summary>The stored details of handle JA000002-US: Jane Doe, otherwise the same as <see cref="Customer"/>.</summary>
    internal const string CustomerJane = """{"code":0,"desc":"","data":{"handle":"JA000002-US","name":{"first_name":"Jane","last_name":"Doe","full_name":"Jane Doe"},"company_name":"","email":"john@example.com","phone":{"country_code":"+1","area_code":"","subscriber_number":"5555551234"},"address":{"street":"1 Main St","number":"","suffix":"","city":"Springfield","state":"IL","zipcode":"62701","country":"US"}}}""";

    /// <summary>A customer handle created.</summary>
    internal const string CustomerCreated = """{"code":0,"desc":"","data":{"handle":"JD000001-US"}}""";

    /// <summary>A registration accepted and active.</summary>
    internal const string DomainCreated = """{"code":0,"desc":"","data":{"id":1234567,"status":"ACT","expiration_date":"2027-12-02 10:00:00","renewal_date":"2027-11-25 10:00:00","activation_date":"2026-12-02 10:00:00"}}""";

    /// <summary>A transfer accepted and pending.</summary>
    internal const string TransferRequested = """{"code":0,"desc":"","data":{"id":1234567,"name":"example.com","status":"REQ","type":"transfer"}}""";

    /// <summary>A refusal for lack of credit (code 310).</summary>
    internal const string CreditTooLow = """{"code":310,"desc":"Credit is not enough!","data":null}""";

    /// <summary>A refusal of the authorization code (code 358).</summary>
    internal const string AuthCodeIncorrect = """{"code":358,"desc":"Provided authorization code is incorrect","data":null}""";

    /// <summary>A refusal for a domain that is not in the account (code 320).</summary>
    internal const string DomainNotInAccount = """{"code":320,"desc":"The domain is not in your account; please transfer it to your account first.","data":null}""";

    /// <summary>A renewal accepted.</summary>
    internal const string Renewed = """{"code":0,"desc":"","data":{"status":"ACT"}}""";

    /// <summary>A change of a domain accepted.</summary>
    internal const string DomainUpdated = """{"code":0,"desc":"","data":{"id":1234567,"status":"ACT"}}""";

    /// <summary>An authorization code.</summary>
    internal const string AuthCode = """{"code":0,"desc":"","data":{"auth_code":"Xy7!secret-epp","type":"external","success":true}}""";

    /// <summary>A customer handle.</summary>
    internal const string Customer = """{"code":0,"desc":"","data":{"handle":"JD000001-US","name":{"first_name":"John","last_name":"Doe","full_name":"John Doe"},"company_name":"","email":"john@example.com","phone":{"country_code":"+1","area_code":"","subscriber_number":"5555551234"},"address":{"street":"1 Main St","number":"","suffix":"","city":"Springfield","state":"IL","zipcode":"62701","country":"US"}}}""";

    /// <summary>A zone with one A record and an SOA the host does not manage.</summary>
    internal const string Records = """{"code":0,"desc":"","data":{"results":[{"name":"example.com","type":"SOA","value":"ns1.openprovider.nl dns@openprovider.eu 0 10800 3600 604800 3600","ttl":3600},{"name":"www.example.com","type":"A","value":"192.0.2.10","ttl":3600}],"total":2}}""";

    /// <summary>A zone change accepted.</summary>
    internal const string ZoneUpdated = """{"code":0,"desc":"","data":{"success":true}}""";

    /// <summary>One page of extensions with reseller prices.</summary>
    internal const string Tlds = """{"code":0,"desc":"","data":{"results":[{"name":"com","status":"ACT","min_period":1,"max_period":10,"prices":{"min_period":1,"max_period":10,"create_price":{"product":{"currency":"USD","price":9.5},"reseller":{"currency":"EUR","price":8.25}},"renew_price":{"product":{"currency":"USD","price":9.5},"reseller":{"currency":"EUR","price":8.75}},"transfer_price":{"product":{"currency":"USD","price":9.5},"reseller":{"currency":"EUR","price":8.5}}}},{"name":"ai","status":"ACT","min_period":2,"max_period":10,"prices":{"min_period":2,"create_price":{"reseller":{"currency":"EUR","price":140}}}}],"total":2}}""";

    /// <summary>The listing of one domain of the account.</summary>
    /// <param name="status">The vendor status.</param>
    /// <param name="locked">Whether the lock is on.</param>
    /// <returns>The body.</returns>
    internal static string ListOne(string status = "ACT", bool locked = false)
    {
        return "{\"code\":0,\"desc\":\"\",\"data\":{\"results\":[" + DomainJson(status, locked) + "],\"total\":1}}";
    }

    /// <summary>One domain of the account.</summary>
    /// <param name="status">The vendor status.</param>
    /// <param name="locked">Whether the lock is on.</param>
    /// <returns>The body.</returns>
    internal static string Domain(string status = "ACT", bool locked = false)
    {
        return "{\"code\":0,\"desc\":\"\",\"data\":" + DomainJson(status, locked) + "}";
    }

    /// <summary>The domain object.</summary>
    /// <param name="status">The vendor status.</param>
    /// <param name="locked">Whether the lock is on.</param>
    /// <returns>The JSON object.</returns>
    private static string DomainJson(string status, bool locked)
    {
        return "{\"id\":1234567,\"domain\":{\"name\":\"example\",\"extension\":\"com\"},\"status\":\"" + status + "\","
            + "\"creation_date\":\"2025-12-02 10:00:00\",\"expiration_date\":\"2026-12-02 10:00:00\","
            + "\"is_locked\":" + (locked ? "true" : "false") + ",\"is_lockable\":true,\"autorenew\":\"off\","
            + "\"is_private_whois_enabled\":false,\"is_private_whois_allowed\":true,"
            + "\"name_servers\":[{\"name\":\"ns1.openprovider.nl\",\"seq_nr\":1},{\"name\":\"ns2.openprovider.be\",\"seq_nr\":2}],"
            + "\"owner_handle\":\"JD000001-US\",\"admin_handle\":\"JD000001-US\",\"tech_handle\":\"JD000001-US\",\"billing_handle\":\"JD000001-US\"}";
    }
}
