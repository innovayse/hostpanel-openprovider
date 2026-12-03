# Openprovider: operator guide

## Test status

**Not yet tested against the Openprovider test environment (sandbox) or the live API.** The plugin has been checked
only against unit tests with stubbed vendor answers, and those tests have not been run yet either. Before you enable it for
customers, run the checks under "Before going live".

## What it does

- Checks whether a domain is available, including premium names and their price.
- Reads the one year reseller prices of every active extension.
- Registers, transfers and renews domains.
- Reads and sets nameservers, the registrar lock, WHOIS privacy, auto renew and the registrant contact, and reads the
  transfer (EPP) code.
- Reads WHOIS data of domains in your account.
- Reads and changes DNS records of domains that use Openprovider DNS.
- Tests the saved credentials.

Not offered: e-mail forwarding, switching DNS management on or off, cancelling an incoming transfer, preparing an
outgoing transfer. The panel shows these as not supported.

## Setting up

1. In the Openprovider control panel, create or pick a user with API access. If you restrict API access to an IP address,
   note the public address of the Hostpanel server.
2. In Hostpanel, open Plugins, upload the signed package and enable **Openprovider**.
3. Fill in:
   - **API username** and **API password**: that user's credentials. The password is stored encrypted and never logged.
   - **API address**: leave empty for the live API (`https://api.openprovider.eu/v1/`).
   - **Allow-listed IP address**: only if Openprovider asks for it.
   - **Test mode**: on to use the sandbox. Test mode needs the sandbox's **HTTPS** address in API address; it never calls
     the live API, and a plain `http://` address is refused.
4. Use **Test connection**. "Authentication failed" means the user name, password or IP restriction is wrong;
   "Unreachable" means the API could not be reached or answered something unexpected.

## How orders behave

- Before a registration or transfer the plugin looks the domain up in your account. If it is already there, the order is
  matched to it instead of buying again, so a retry after a network problem never charges twice.
- When Openprovider cannot be reached or answers unexpectedly, the order stays pending and is retried; it is never shown
  as registered.
- A transfer stays pending until Openprovider reports the domain active.
- A refusal (not enough credit, wrong transfer code, extension not supported, invalid contact or nameserver) is shown
  with its reason; Openprovider's own message text is not shown or logged.

## Contacts

Phone numbers must be in the form `+CC.NUMBER` (for example `+31.201234567`) and countries a two letter code. When the
registrant's name or organization changes, the plugin creates a new contact handle for that domain; other domains that
shared the old handle are not touched.

## Before going live

Run each of these once in the sandbox and check the result in the Openprovider control panel:

1. Test connection.
2. Availability of a free and of a registered name.
3. Register a domain; repeat the same order and confirm only one domain was created.
4. Transfer with a wrong and with a right code.
5. Renew, set nameservers, lock and unlock, read the EPP code.
6. Change the registrant; add, change and delete a DNS record.
7. Price list.

See "Unverified" in the README for the points these checks confirm.
