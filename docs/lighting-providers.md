# Multiple lighting backends — first implementation

Lumen's existing Meross integration remains the default. A provider router now allows additional
lighting services to expose bulbs through the existing `IBulbService` contract. Meross retains its
original IDs; other providers use a stable `provider:vendor-id` ID, so a Tapo bulb and a Meross
bulb can appear in the same group, Daylight selection or routine without collisions.

This is an experimental first slice, not a claim of universal bulb or brand compatibility.

## Lighting settings and theming

The existing settings screen now has one **Lighting** row, which opens a native, themed dialog. It contains
Lights & groups and separately reports each available provider's connection status. Meross account
management and Tapo connection/management (including removing its saved connection) are accessed here.
The status is an in-memory snapshot refreshed while the dialog is open; viewing it does not make any
extra network calls. The ordinary home controls, groups and routines remain unchanged. In the existing
Choose lights screen, the provider name appears above a bulb's name when multiple providers are configured.
The dialog uses Lumen's existing dialog and card resources, including its theme-aware dialog fill and
quiet text brush, with the same touch-friendly actions. Test the stock and imported themes on Windows.

## Tapo (experimental, direct local control)

- Intended models: **L530/L535 colour and tunable-white bulbs with SMART KLAP v2 HTTP firmware**.
  Other protocols, HTTPS-only firmware, dim-only models and strips are not enabled.
- Existing Meross setup is still required to reach Lumen's settings.
- Add bulbs in the official Tapo app first. Find each bulb's private IPv4 address in the app or
  router, and reserve it in the router's DHCP settings so it stays stable.
- On the same LAN, in **Lumen settings → Lighting → Tapo → Connect/Manage**, enter all the bulb IPs (comma separated)
  and your Tapo account email/password. Save and restart. A configuration is only replaced after
  all supplied bulbs authenticate and report a supported model and stable identity.
- Open **Lighting → Lights & groups** and select the Tapo bulbs along with your existing Meross bulbs.
  If their IPs change, re-enter the complete address list. If a different device answers at an old
  IP, Lumen rejects it rather than controlling the wrong device.
- Commands cover power, brightness, RGB colour and white temperature. State is polled every
  five seconds (when the previous poll has finished). Identify briefly changes power and restores it.
  A failed command is not automatically replayed. No cloud token or password is included in backups.
- Only private IPv4 addresses are accepted; no redirects, cloud fallback, proxy or default
  credentials. The protocol uses an authenticated encrypted payload on local HTTP. The derived
  credential can authenticate as the account and is stored only in Lumen's Windows DPAPI-encrypted
  secret store. Never transfer or share that file. Third-party/local access may need enabling in the
  Tapo app depending on firmware.
- A failed inventory refresh is not represented as an empty inventory: that prevents setup
  or backup restore deleting other-provider lights during an outage. Already-configured lights
  are still independently routed. Removing a provider is explicit, and existing tiles may remain
  until you remove them in Lighting → Lights & groups.
- The Windows setup screens, native AOT publish, theming and physical devices need verification. The
  adapter is opt-in. Until real L530/L535 testing is successful, keep it experimental.

## Next providers (research, not implemented)

| Platform | Direction | Open questions |
| --- | --- | --- |
| Meross | Existing cloud provider stays unchanged | Mixed-provider regression and account-expiry UX |
| Tapo | Direct authenticated KLAP v2 LAN adapter | Test actual models and firmware; auto-discovery, alternate AES/HTTPS transports, dim-only capabilities |
| Surplife | Some Wi-Fi bulbs use Magic Home/Flux LED over LAN; Bluetooth devices need a different adapter | Obtain exact models, Wi-Fi versus BLE, protocol version, verify status and colour-temperature control |
| Xiaomi Mi Home | Xiaomi's official Xiaomi Home integration uses OAuth and MIoT. Local MIoT/miio depends on model, region and gateway. | Obtain model and account server region; use an authorised OAuth client/SDK or explicit device-local configuration. Do not borrow another app's OAuth credentials. |
| Laser SmartHome / Connect SmartHome | Excluded: Laser directs developers to the Tuya platform for its smart-home API. Laser is also retiring its original app. | Reconsider only if a specific device has a verified non-Tuya control path. |
| Amazon Alexa | Not a separate brand of the household's bulbs. The official Smart Home skill API allows Alexa to send directives to a provider, not a generic client to enumerate/control all devices linked to Alexa. | Keep voice control in Alexa; confirm need for a separate Lumen Alexa feature rather than guessing an undocumented account API. |
| Smart Life / Tuya | Explicitly excluded | None |

No Home Assistant installation or third-party service is required for the Tapo adapter. A bridge
could be considered for hardware that lacks a stable direct protocol, but that would be a
separate option and needs agreement.

## Verify before merging

1. Run all existing tests plus `dotnet test tests/Lumen.Tapo.Tests/Lumen.Tapo.Tests.csproj`.
   The new test project checks mixed provider IDs/routing and outage isolation, KLAP challenge and
   cipher vectors, signed response validation, authentication rejection, command format, RGB and
   Kelvin conversion, discovery metadata, identity mismatch and identify restoration.
2. On Windows, build/publish using the README's release instructions. Meross-only setup,
   sample mode and settings must behave as before. Check Lighting settings with the default, light,
   dark, and imported themes; keyboard focus, screen reader names, touch targets, and both configured
   and unconfigured provider rows must remain readable and usable.
3. On a test LAN, provision one L530/L535 in Tapo and enter the local IP in Lumen. Check power,
   brightness, blue/red/green, warm/cool white, identify, and externally initiated changes.
   Check reconnect after unplugging/replugging, credential errors, wrong IP and changed DHCP lease.
4. Mix a Tapo bulb and Meross bulb in a group and routine, pin the group, use undo/redo, restart,
   run the routine, disconnect each backend separately, then check backup/export and restoration.
   Do not restore a mixed-device backup to a fresh installation before the secondary provider
   has been configured. Further work should make this flow provider-aware.
5. Confirm encrypted secret file contains no plaintext password (never output its contents),
   the backup contains no credential, and logs do not include addresses, credentials or responses.

## Protocol references

- [TP-Link Tapo/Kasa device support](https://www.home-assistant.io/integrations/tplink/)
- [python-kasa KLAP transport documentation](https://python-kasa.readthedocs.io/en/latest/_modules/kasa/transports/klaptransport.html)
  (protocol behaviour reference; independent C# implementation with a deterministic cross-language test vector)
- [Magic Home/Flux LED compatibility](https://www.home-assistant.io/integrations/flux_led/)
- [Xiaomi's official Xiaomi Home integration](https://github.com/XiaoMi/ha_xiaomi_home)
- [Laser smart-home API (Tuya)](https://help.laserco.com.au/support/solutions/articles/51000414010-laser-smart-home-products-api-documentation)
- [Laser SmartHome retirement](https://help.laserco.com.au/support/solutions/articles/51000527452-laser-smarthome-is-retiring-how-to-move-to-connect-smarthome)
- [Amazon Alexa Smart Home Skills](https://developer.amazon.com/en-US/alexa/devices/connected-devices/development-resources/smart-home-skills)
