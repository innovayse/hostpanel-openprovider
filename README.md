# Openprovider registrar plugin for Hostpanel

A registrar plugin (`PluginType.Registrar`) for [Openprovider](https://www.openprovider.com), built on the public
`Hostpanel.Sdk` 3.19.0 package. It lives in its own repository and is not part of the host
(innovayse/hostpanel#1100).

- Plugin id: `openprovider`
- Entry point: `Hostpanel.Plugins.Openprovider.OpenproviderRegistrarPlugin`
- Contracts: `IRegistrarOperationsPlugin` and `IRegistrarWhoisPlugin` (capabilities `registrarOperations`, `registrarWhois`)
- Operator guide: [`docs/operator-guide.md`](docs/operator-guide.md)

## Layout

```
src/Hostpanel.Plugins.Openprovider/      the plugin (net8.0) and plugin.json
  Api/        login, token cache, HTTP envelope, endpoint resolution, vendor error codes
  Domains/    domain names, the vendor domain object, lookups, refusal mapping
  Contacts/   customer handle <-> RegistrarContact, phone numbers
  Dns/        zone records <-> RegistrarDnsRecord
  Pricing/    TLD price list
tests/Hostpanel.Plugins.Openprovider.Tests/   xunit tests against StubHttpServer
docs/operator-guide.md
```

## Where each operation goes

All paths are relative to `https://api.openprovider.eu/v1/`. They come from the vendor's Swagger 2.0 reference
(`https://docs.openprovider.com/swagger.json`, written for `/v1beta`; the vendor says `/v1` is functionally identical and
`/v1beta` is switched off on 30 June 2027).

| Operation | Vendor call |
|---|---|
| Login | `POST auth/login` `{username, password, ip}` → `data.token` |
| `CheckAvailabilityAsync` | `POST domains/check` `{domains:[{name, extension}], with_price}` |
| `RegisterAsync` | `GET domains?full_name=` first, then `POST customers` (one handle per distinct role contact), then `POST domains` |
| `TransferAsync` | `GET domains?full_name=` first, then the customer handles as for `RegisterAsync`, then `POST domains/transfer` (`auth_code`, `period`, `unit`) |
| `RenewAsync` | `GET domains/{id}`, then `POST domains/{id}/renew` `{id, domain, period}` |
| `CheckDomainActiveAsync` | `GET domains/{id}` |
| `GetEppCodeAsync` | `GET domains/{id}/authcode` |
| `SetNameserversAsync`, `SetAutoRenewAsync`, `SetWhoisPrivacyAsync`, `SetRegistrarLockAsync` | `GET domains/{id}`, then `PUT domains/{id}` (`name_servers`, `autorenew`, `is_private_whois_enabled`, `is_locked`) |
| `GetContactAsync` | `GET domains/{id}` → `owner_handle` → `GET customers/{handle}` |
| `SetContactAsync` | as above, then `PUT customers/{handle}` (same holder, handle used by this domain only, checked with `GET domains?contact_handle=`) or a handle that already holds the contact (`GET customers?email_pattern=` + `GET customers/{handle}`), else `POST customers`, then `PUT domains/{id}` `{owner_handle}` |
| DNS records | `GET dns/zones/{name}/records`, `PUT dns/zones/{name}` with `records.add`, `records.update` (`original_record`, `record`) or `records.remove` |
| `GetTldPricingAsync` | `GET tlds?with_price=true&is_active=true`, paged |
| `GetWhoisAsync` | `GET domains?full_name=` then `GET customers/{owner_handle}` |
| `TestConnectionAsync` | a fresh `POST auth/login` |
| `CancelTransferAsync`, `InitiateOutgoingTransferAsync` | `NotSupported`: no documented endpoint |

E-mail forwarding (`IRegistrarEmailForwardingPlugin`) and the DNS management switch (`IRegistrarDnsManagementPlugin`) are
not implemented: the reference has no e-mail forwarding endpoint (the `mailcow` endpoints are a separate paid mailbox
product), and turning DNS management off would mean deleting the zone, which is not a switch the host should flip.
The host treats both as `NotSupported`.

## Idempotency and failing safely

- The vendor has no idempotency key, and the SDK's register and transfer contexts carry no order reference. Every
  registration and transfer therefore looks the domain up in the account first (`GET domains?full_name=`) and answers
  `AlreadyApplied` with the existing domain id when it is there. A retry after a timeout never buys a domain twice
  (test `Register_TimeoutThenRetry_NeverRegistersTwice`).
- A refusal that says the domain already exists (codes 311, 326, 346, 362) is checked against the account once more, so
  an order that raced an earlier one finds it.
- A timeout, a transport error, a redirect, a 5xx answer, or a body that is not the documented envelope throws: the
  outcome is unknown, the host keeps the order pending and retries. An order is reported registered only when the vendor
  answered success with a domain id; it is complete only when the status is `ACT`, otherwise the host polls
  `CheckDomainActiveAsync`.
- A renewal is `AlreadyApplied` when the expiry the vendor reports is already at or past the host's
  `CurrentExpiresAt` plus the years.
- A vendor error code is a refusal result (`RegistrarRefusalReason`), never an exception; a code that means the account
  does not hold the domain (320, 365, 500, 353) is `NotFound`.

## Security

- The password and the bearer token are never logged, never put in a result or an exception message, and print as `***`
  (`[SecretMember]` records). The host stores the saved password encrypted (it is a `secret` setting with the `apiKey`
  connection role).
- The token is kept only in memory, keyed by a SHA-256 hash of address, user name and password; it is refreshed after 12
  hours (the vendor documents 48) and at once when the vendor refuses it (HTTP 401 or code 196), with one retry.
- Only HTTPS addresses without user info, query or fragment are accepted. Test mode never falls back to the live API
  and refuses the live host as its address. Every answer is checked to come from the configured origin
  (`PluginHttp.EnsureFinalHost`), read with a 4 MiB limit and a deadline, and no request path can leave that origin.
- The vendor's `desc` text is never kept: it can repeat a domain or a contact detail. Logs carry the operation name and
  the vendor's numeric code only.
- Input is validated before any call: domain names (IDN to punycode, label rules), nameserver host names, years 1 to 10,
  contacts (e-mail, EPP phone `+CC.NNNN`, two letter country, field lengths), DNS records (type, host, value, TTL,
  priority), the authorization code length and the allow-listed IP address.

## Unverified

Everything below is a reasoned choice where the vendor's documentation is silent. Check each against the sandbox before
going live.

1. **Sandbox address.** The only sandbox address found in the vendor's help centre is
   `http://api.sandbox.openprovider.nl:8480/v1beta/`, plain HTTP. The plugin refuses plain HTTP, so test mode works only
   with an HTTPS sandbox address. If the sandbox has none, test mode reports "not configured".
2. **Domain status codes.** The reference documents `status` only as a string. The plugin treats `ACT` as active, `FAI`
   and `DEL` as failed, and anything else (`REQ`, `SCH`, `PEN`, ...) as still in progress.
3. **Dates.** Dates are read as UTC; the reference does not state a time zone. The expiry used is `expiration_date`
   (the reference says `renewal_date` is the date to renew by).
4. **Phone numbers.** The vendor's phone has `country_code`, `area_code` and `subscriber_number`. The host's EPP form
   does not separate the area code, so the plugin sends an empty `area_code` and the whole national number as the
   subscriber number.
5. **Street and house number.** The whole address line goes in `street`, `number` is sent empty. Some extensions may
   require a house number.
6. **DNS record names.** Written relative to the zone with an empty name for the apex; a name read back is normalized
   whether the vendor answers it relative or fully qualified. The zone `PUT` body carries both `name` and `domain`.
7. **TLD prices.** The reference does not say for how many years a price is quoted. Only the one year price is
   answered, the reseller price is used, and an extension whose minimum period is over one year is left out.
8. **Extended attributes.** Registry attributes the host collected are sent as `additional_data` under their own key
   (snake case keys only). The plugin declares no `domainFields`, so the host collects none today.
9. **Role contacts on a contact change.** `SetContactAsync` changes the owner handle only; admin, tech and billing handles
   are set at registration and transfer.
10. **Handle reuse.** Registration, transfer and a contact change look for a customer handle with the same e-mail
    (`GET customers?email_pattern=`) and reuse one only when its stored details agree on every member; a failed search
    falls back to creating a handle.
11. **WHOIS.** Answers the data the account holds for its own domains; a domain held elsewhere is `NotFound`.
12. **Transfer period and auto renewal.** `TransferDomainRequest` documents `period`, `unit` and `autorenew`. The
    transfer sends `period` (the host's `Years`, one to ten) and `unit` `y`. The SDK's transfer context carries no auto
    renewal choice, so `autorenew` is not sent and the vendor's documented default (`default`, the account setting)
    applies; `SetAutoRenewAsync` changes it afterwards.

## Tests

`tests/Hostpanel.Plugins.Openprovider.Tests` runs the plugin against `StubHttpServer`, an in-memory
`HttpMessageHandler` behind an `IPanelTransport`, with reply bodies shaped exactly as the Swagger definitions and error
codes from the vendor's error code page. They cover success, vendor error codes, a timeout, a retry that must not
register twice, token refresh, one login for concurrent calls, handle reuse, configuration safety, secret masking, and the SDK's `RegistrarContract` checks
(`AssertRegisterIsIdempotentAsync`, `AssertUnknownDomainIsNotFoundAsync`, `AssertWhoisAnswersAsync`,
`AssertTestConnectionAnswersAsync`, `AssertHidesSecrets`).

The tests have been written but not run yet.

## Host requirement

The plugin needs Hostpanel **0.12.0** or later (`minHostVersion`), the first host release that ships
`Hostpanel.Sdk` 3.19.0 according to the SDK's `PluginSdkHostReleases` table. The SDK is pinned to exactly 3.19.0 in
`Directory.Packages.props`; moving the pin means moving `minHostVersion` with it.

## Settings

Configured on the Integrations page after installing the plugin. The full operator guide is
[docs/operator-guide.md](docs/operator-guide.md).

| Key | Type | Required | Meaning |
|---|---|---|---|
| `username` | text | yes | The Openprovider user name that has API access. |
| `password` | secret | yes | The password of that user. Stored encrypted by the host and never logged. |
| `apiUrl` | url | no | Empty for the live API; required in test mode: the HTTPS address of the sandbox API. |
| `clientIp` | text | no | The public IP address the API user is restricted to, when Openprovider asks for one. |
| `testMode` | boolean | no | Calls the sandbox address above and never the live API; default off. |

## Testing status

Tested against vendor test environment: not yet.

The unit tests run the plugin against a local stub of the Openprovider API. Before the first live use, run through the
assumptions listed above and in the operator guide on a Openprovider test account.

## Marketplace listing

The cover and three screenshots are in `screenshots/` (1600 by 1000, WebP) and ship in the package; their editable SVG
sources are in `design/`. They are mockups of this plugin's own screens with generic example data only.

## Brand assets

The plugin icon, the cover and the screenshots show the official Openprovider logo, unaltered: the file that www.openprovider.com, the website of Openprovider, serves as its own logo
(`https://www.openprovider.com/images/op-logo-new.svg`). The logo was taken from that file. The logo is drawn for a dark background, so the icon and the design sources place it on a plain dark panel; the logo itself is untouched. The icon is that file with only `role="img"`, a `<title>` and the background panel added to the root. The design
sources in `design/` use its path data character for character inside a group whose `transform` only sets position
and size, and the cover and the screenshots are rendered from them at 1600 by 1000. `BrandAssetsTests` pins the path
data. The Openprovider name and logo belong to Openprovider and are used here only to identify the service this plugin connects
to; they are not licensed under this repository's license.

## Development

Rules for changing this repository are in [rules/](rules/README.md). Build and test in a container with the
repository's `.editorconfig`; warnings are errors:

```bash
dotnet build -p:NuGetAudit=false
dotnet test --no-build
```

CI (`.github/workflows/ci.yml`) builds, tests and stages the unsigned package on every pull request. Releases are made
only by a maintainer by pushing a `vX.Y.Z` tag: `.github/workflows/release.yml` builds, tests, packs, signs the package
with the `PLUGIN_SIGNING_KEY` secret of the protected `release` environment, attaches the zip to the GitHub release
and uploads it to the marketplace, as described in [rules/plugin.md](rules/plugin.md).

License: proprietary, all rights reserved by Innovayse (see `LICENSE`).
