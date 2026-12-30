# Multiple lighting backends

Lumen's existing Meross integration remains the default. A provider router allows additional
lighting services to expose bulbs through the existing `IBulbService` contract. Meross retains its
original IDs; other providers use a stable `provider:vendor-id` ID, so a Tapo bulb and a Meross
bulb can appear in the same group, Daylight selection or routine without collisions.

This is experimental. It has not been tested on physical Tapo, Surplife or Yeelight hardware, and is
not a claim of universal bulb or brand compatibility.

## How lights connect

No brand asks for an IP address or a router reservation.

| Brand | How it connects | What you do first | What doesn't work |
| --- | --- | --- | --- |
| Meross | Account sign-in (unchanged) | Add lights in the Meross app | |
| Tapo | Tapo account sign-in, lights found automatically | Add bulbs in the Tapo app. Newer firmware also needs **Third-Party Compatibility** turned on | Models other than L530 and L535 |
| Surplife | Lights found automatically | Add bulbs in the Surplife app and pick a still colour or white | Bluetooth bulbs, newer wrapped protocols, light strips and effects |
| Xiaomi / Yeelight | Lights found automatically | Turn on **LAN Control** for each light in the Yeelight app | Mi Home devices that aren't Yeelight colour Wi-Fi lights |

To connect, open **Settings → Lighting**, choose the brand, and follow the one button. Lumen restarts,
then **Lighting → Lights & groups** lists what it found. To add a light bought later, open the brand
again and repeat. Lights that are switched off during a later search stay saved. **Remove and
restart** forgets the brand. Meross setup is still required first to reach Lumen's settings.

### Finding lights, and finding them again

Lumen saves each light's identity, never its address. It searches from every private network adapter
of the tablet, and only asks. The search changes nothing on a device.

| Brand | Search | When an address changes |
| --- | --- | --- |
| Tapo | TP-Link discovery on UDP 20002 | When a bulb stops answering, or another bulb answers in its place, Lumen searches again and signs in at the new address. The bulb's ID is checked before any command |
| Surplife | UDP broadcast on port 48899 | Lumen searches every 15 seconds, so a command goes to the latest address. A refused connection triggers another search |
| Xiaomi / Yeelight | Multicast to 239.255.255.250:1982 | As Surplife |

The tablet and the lights must be on the same network and subnet. Guest Wi-Fi, "client isolation",
separate VLANs and a blocking firewall all stop discovery, and there is no manual address field to
fall back on. If Windows asks, allow Lumen on private networks.

## Lighting settings and theming

The settings screen has one **Lighting** row, which opens a native, themed dialog. It contains
Lights & groups and separately reports each provider's connection status. Meross account management
and the other brands' connect, manage and remove actions are here. The status is an in-memory snapshot
refreshed while the dialog is open. The ordinary home controls, groups and routines are unchanged. In
the Choose lights screen, the provider name appears above a bulb's name when other brands are connected.
The dialog uses Lumen's existing dialog and card resources. Test the stock and imported themes on Windows.

## Tapo

- **Sign in:** the email and password are used to derive the local KLAP v2 credential. The password is
  not stored and no request goes to TP-Link's cloud. The credential can authenticate as the account and
  is kept only in Lumen's Windows DPAPI-encrypted secret store. Never transfer or share that file. It is
  not included in backups. After changing the Tapo password, sign in again.
- **Newer firmware:** from about version 1.4, bulbs speak TP-Link's newer TPAP protocol unless
  **Third-Party Compatibility** is on (Tapo app, **Me → Third-Party Services**). TPAP is undocumented and
  Lumen doesn't implement it. TP-Link says turning the switch on may reduce the security of your devices.
  If a future firmware removes KLAP, Lumen will not be able to control Tapo bulbs.
- **Models:** L530 and L535 colour and tunable-white bulbs using KLAP v2 over HTTP.
- Commands cover power, brightness, RGB colour and white temperature. State is polled every five seconds
  (when the previous poll has finished). Identify briefly changes power and restores it. A command is not
  automatically replayed.

## Surplife and Xiaomi / Yeelight

Neither needs a cloud username or password. Lumen only saves lights that answer the search and report a
readable state. Both protocols are unencrypted and discovery is not cryptographic authentication, so use
a trusted home network. State is polled every 15 seconds without overlapping poll cycles. Two devices
claiming one identity are ignored.

- **Surplife:** the checksummed legacy Magic Home RGBCW 14-byte state / 9-byte command protocol, model
  bytes 0x07 or 0x35 in static RGB or white mode. Surplife shares its maker with Magic Home, but which
  Surplife bulbs still speak this protocol is **unconfirmed without hardware**. If yours doesn't, Lumen
  won't find or read it, and there is no workaround here. If the bulb is off, turn it on before editing
  its appearance to avoid a flash. This may limit saved off-state appearances in routines.
- **Xiaomi / Yeelight:** the published Yeelight developer LAN protocol, not Xiaomi Home account login.
  Only colour Wi-Fi lights advertising get_prop, set_power, set_bright, set_rgb and set_ct_abx are
  eligible. A light without a LAN Control setting can't be used. Other MIoT devices, gateways and
  Bluetooth or Zigbee bulbs are out of scope. Firmware-dependent command limits and narrower
  colour-temperature ranges may affect some devices. Editing appearance while a bulb is off is not
  supported.

## Provider scope and next steps

| Platform | Direction | Open questions |
| --- | --- | --- |
| Meross | Existing cloud provider stays unchanged | Mixed-provider regression and account-expiry UX |
| Tapo | Account sign-in, discovery and KLAP v2 | Test actual models and firmware. TPAP, dim-only capabilities |
| Surplife | Experimental legacy RGBCW Magic Home adapter | Test exact models. Add wrapped and BLE protocols only when verified |
| Xiaomi Mi Home | Experimental Yeelight full-colour LAN subset | Obtain actual model and account region for other MIoT devices. Implement broader cloud support using an authorised OAuth client/SDK. Do not borrow another app's OAuth credentials. |
| Laser SmartHome / Connect SmartHome | Excluded: Laser directs developers to the Tuya platform for its smart-home API. Laser is also retiring its original app. | Reconsider only if a specific device has a verified non-Tuya control path. |
| Amazon Alexa | Not a separate brand of the household's bulbs. The official Smart Home skill API allows Alexa to send directives to a provider, not a generic client to enumerate/control all devices linked to Alexa. | Keep voice control in Alexa; confirm need for a separate Lumen Alexa feature rather than guessing an undocumented account API. |
| Smart Life / Tuya | Explicitly excluded | None |

No Home Assistant installation or third-party service is required for the Tapo adapter. A bridge
could be considered for hardware that lacks a stable direct protocol, but that would be a
separate option and needs agreement.

## Verify before merging

1. CI runs every project in `tests/`. The provider tests use fakes only. They check mixed provider IDs
   and outage isolation, KLAP vectors, the discovery probe and parser, sign in to found bulbs, that no
   address or password is saved, that a moved light is found again, and identity mismatches.
2. On Windows, check Meross-only setup and sample mode behave as before. Check Lighting settings with
   the default, light, dark and imported themes: keyboard focus, screen reader names and touch targets.
3. On a test network, connect one L530 or L535, one Surplife bulb and one Yeelight. Check that each is
   found with no address typed, then power, brightness, colour, warm and cool white, identify, and
   changes made in the brand app. Check Windows Firewall doesn't block the search.
4. Give each light a new address (for example by restarting the router with a changed DHCP range) and
   check Lumen picks it up without any action. Try a Tapo bulb with Third-Party Compatibility off.
5. Mix a Tapo bulb and a Meross bulb in a group and routine, pin the group, use undo and redo, restart,
   run the routine, disconnect each brand separately, then check backup and restore. Do not restore a
   mixed-brand backup to a fresh installation before the other brands have been connected.
6. Confirm the secret store contains no plaintext password (never output its contents), the backup
   contains no credential, and logs include no addresses, credentials or responses.

## Protocol references

- [python-kasa TP-Link discovery](https://github.com/python-kasa/python-kasa/blob/master/kasa/discover.py)
  and [KLAP transport](https://github.com/python-kasa/python-kasa/blob/master/kasa/transports/klaptransport.py)
  (protocol behaviour reference; independent C# implementation)
- [Tapo Third-Party Compatibility and TPAP](https://mihai.dinculescu.dev/posts/tapo-speaks-tpap/)
  and [TP-Link's FAQ](https://www.tp-link.com/us/support/faq/4416/)
- [flux_led discovery](https://github.com/lightinglibs/flux_led/blob/master/flux_led/scanner.py)
  and [Magic Home compatibility](https://www.home-assistant.io/integrations/flux_led/)
- [Legacy Magic Home wire protocol and framing](https://github.com/Highsteads/MagicHome/blob/main/docs/PROTOCOL.md)
- [Yeelight developer LAN protocol specification](https://www.yeelight.com/download/Yeelight_Inter-Operation_Spec.pdf)
- [Xiaomi's official Xiaomi Home integration](https://github.com/XiaoMi/ha_xiaomi_home)
- [Laser smart-home API (Tuya)](https://help.laserco.com.au/support/solutions/articles/51000414010-laser-smart-home-products-api-documentation)
- [Laser SmartHome retirement](https://help.laserco.com.au/support/solutions/articles/51000527452-laser-smarthome-is-retiring-how-to-move-to-connect-smarthome)
- [Amazon Alexa Smart Home Skills](https://developer.amazon.com/en-US/alexa/devices/connected-devices/development-resources/smart-home-skills)
