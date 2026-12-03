# Changelog

All notable changes to this plugin are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the plugin follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0]

The first release; the version in `plugin.json` and the project is 1.0.0, and the release tag is `v1.0.0`.

### Added

- Openprovider registrar plugin published by Innovayse: availability, register, transfer and renew through the
  Openprovider REST API, with nameservers, lock, contacts, DNS records and WHOIS.
- Built on `Hostpanel.Sdk` 3.19.0, manifest version 2, for host 0.12.0 or later. Contact phones are read from the host-parsed `RegistrarContact.PhoneNumber`; a retried order and a contact change reuse a customer handle that already holds the same contact instead of creating a duplicate. Concurrent calls of one account log in once. A transfer sends the documented `period` and `unit`; `autorenew` is left to the vendor default because the SDK transfer context has no such choice. Not yet tested against the vendor's test environment.
