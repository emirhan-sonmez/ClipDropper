# ClipDropper Protocol v2

Version 2 replaces the v1 protocol completely. v1 clients are not supported.

Two transports are used:

- **BLE GATT**: discovery, authentication, control messages, small payloads, and a fallback for blobs when there is no shared LAN (school or guest Wi-Fi with client isolation).
- **HTTPS on the LAN**: large payloads. TLS uses a self-signed PC certificate that is pinned during pairing.

All multi-byte integers are big-endian. `||` means concatenation. Strings are UTF-8. `b64url` means base64url without padding. Hex values are lowercase.

## 1. Identities and keys

| Name | Size | Owner | Storage |
|---|---|---|---|
| `pcId` | 16 bytes | PC, random at first run | Registry, plain |
| `pcName` | ≤ 64 bytes UTF-8 | PC, machine name | — |
| PC TLS certificate | ECDSA P-256, self-signed, 10 years, CN=`ClipDropper <pcId hex>` | PC | PFX in registry, DPAPI (CurrentUser) |
| `certFp` | 32 bytes | SHA-256 of the certificate DER | — |
| `deviceId` | 16 bytes | iPhone, random at first run | Keychain |
| `deviceName` | ≤ 64 bytes UTF-8 | iPhone (`UIDevice.name`) | — |
| `deviceKey` | 32 bytes | PC generates during pairing, one per device | PC: registry, DPAPI. iPhone: Keychain, `AfterFirstUnlockThisDeviceOnly` |

KDF: HKDF-SHA256 (RFC 5869). MAC: HMAC-SHA256. AEAD: AES-256-GCM with a 12-byte nonce and a 16-byte tag.

## 2. GATT layout

| Item | UUID | Properties |
|---|---|---|
| Service | `26b16ef3-bdc2-4e87-a246-b5f711da04a6` | primary, advertised |
| INFO | `89c5b021-399b-4a70-808d-e635661cc200` | read |
| RX (iPhone → PC) | `9050329b-66fc-4b96-a270-c429cfac879d` | write, write without response |
| TX (PC → iPhone) | `28aa3bac-a91b-4d3c-956c-f723ec43e818` | notify |

All characteristics use `GattProtectionLevel.Plain`. Security comes from the application layer below, not from BLE pairing. This avoids the system Bluetooth pairing dialog and makes reconnects instant.

INFO returns the UTF-8 JSON `{"v":2,"pc":"<pcId hex>","n":"<pcName>"}`.

The PC keeps state **per GATT session** (`GattSession.DeviceId`). Authorization is never global.

### 2.1 Fragmentation

A message can be larger than one ATT payload. Each write or notification carries one fragment:

```
fragment = flag(1) || chunk
flag     = 0x01 if more fragments follow, 0x00 for the last fragment
```

Fragment size = `min(negotiated ATT MTU - 3, 512) - 1` bytes of chunk. The receiver concatenates chunks until a fragment with flag `0x00` arrives. An assembled message larger than 65 536 bytes is a protocol error: drop the buffer and disconnect the session. Any flag value other than 0x00 or 0x01 is also a protocol error.

The iPhone writes with *write without response* when `canSendWriteWithoutResponse` is true and waits for `peripheralIsReady(toSendWriteWithoutResponse:)` otherwise. Control messages (HELLO, AUTH, PAIR) use *write with response*.

### 2.2 Message types

`message = type(1) || body`

Plaintext (before authentication):

| Type | Name | Direction | Body |
|---|---|---|---|
| 0x01 | HELLO | i→P | `deviceId(16) \|\| nonceI(16)` |
| 0x02 | CHALLENGE | P→i | `nonceP(16)` |
| 0x03 | UNKNOWN_DEVICE | P→i | empty |
| 0x04 | AUTH | i→P | `HMAC(deviceKey, "CD2-AUTH" \|\| deviceId \|\| nonceI \|\| nonceP)` (32) |
| 0x05 | WELCOME | P→i | `HMAC(deviceKey, "CD2-WELCOME" \|\| deviceId \|\| nonceI \|\| nonceP)` (32) |
| 0x06 | DENIED | P→i | empty |
| 0x10 | PAIR | i→P | `deviceId(16) \|\| nonceI(16) \|\| proof(32) \|\| deviceName(utf8, ≤ 64)` |
| 0x11 | PAIR_OK | P→i | `nonceP(16) \|\| sealedKey(48)` |
| 0x12 | PAIR_FAIL | P→i | `reason(1)`: 1 = no active pairing or expired, 2 = bad proof, 3 = rate limited |
| 0x20 | SEALED | both | see §4 |

Before WELCOME, the PC ignores everything except HELLO, AUTH and PAIR. After WELCOME, both sides accept only SEALED. Anything else is a protocol error and ends the session.

## 3. Pairing (BLE only, no LAN needed)

1. The user opens "Pair new iPhone" on the PC. The PC creates `pairSecret` (32 random bytes), valid for **120 s** and **one successful use**, and shows a QR code:

   ```
   clipdropper://pair?v=2&pc=<pcId hex>&n=<pcName, percent-encoded>&s=<pairSecret b64url>&fp=<certFp b64url>
   ```

2. The iPhone scans the code (in-app camera, or the system camera through the URL scheme), connects to the service, reads INFO and checks that `pc` matches.
3. The iPhone sends PAIR with a fresh `nonceI` and:

   ```
   proof = HMAC(pairSecret, "CD2-PAIR" || pcId || deviceId || nonceI)
   ```

4. The PC verifies the proof in constant time. On success it:
   - generates `deviceKey` and `nonceP`;
   - computes `pk = HKDF(ikm=pairSecret, salt=nonceI || nonceP, info="CD2-PAIR-KEY", L=32)`;
   - computes `sealedKey = AES-GCM(pk, nonce=12 zero bytes, aad="CD2-PAIR-OK" || pcId || deviceId, plaintext=deviceKey)`, which is ciphertext(32) || tag(16);
   - stores the device, invalidates `pairSecret`, and sends PAIR_OK.

   A zero nonce is safe here because `pk` is unique per pairing.
5. The iPhone opens `sealedKey`, stores `{pcId, pcName, certFp, deviceKey}` in the Keychain, and then runs the normal authentication (§4) on the same connection.
6. After 5 failed PAIR attempts within one pairing window, the window is closed (PAIR_FAIL 3).

`pairSecret` never travels over the air. A QR photo taken after the window closes is useless.

## 4. Session authentication and sealed messages

1. iPhone → HELLO(`deviceId`, `nonceI`).
2. PC: if the device is unknown, it sends UNKNOWN_DEVICE. Otherwise it sends CHALLENGE(`nonceP`).
3. iPhone → AUTH. The PC verifies it in constant time. On failure it sends DENIED and disconnects the session.
4. PC → WELCOME. The iPhone verifies it in constant time, which gives mutual authentication. On failure it disconnects.
5. Both sides derive the session keys:

   ```
   okm  = HKDF(ikm=deviceKey, salt=nonceI || nonceP, info="CD2-SESSION", L=64)
   kI2P = okm[0..32)    iPhone → PC
   kP2I = okm[32..64)   PC → iPhone
   ```

A SEALED message body is `counter(8) || ciphertext || tag(16)`:

```
nonce = 0x00000000 || counter(8)
aad   = 0x20 || counter(8)
ciphertext || tag = AES-GCM(kDir, nonce, aad, inner)
```

The counter starts at 1 for each direction and increments by one per message. The receiver requires `counter > lastCounter`, otherwise it is a protocol error. A failed open is also a protocol error. Each new authentication creates new keys, so counters never repeat under the same key.

### 4.1 Inner messages

`inner = innerType(1) || body`

| Type | Name | Direction | Body |
|---|---|---|---|
| 0x01 | TEXT | both | UTF-8 text |
| 0x02 | OFFER | both | JSON `Offer` |
| 0x03 | ENDPOINT | P→i | JSON `{"hosts":["192.168.1.20",...],"port":51234}` |
| 0x04 | PING | both | empty |
| 0x05 | PONG | both | empty |
| 0x06 | ACK | both | JSON `{"id":"<hex>"}`; the blob or text was applied |
| 0x08 | BLOB_START | both | JSON `Offer` |
| 0x09 | BLOB_DATA | both | `id(16) \|\| offset(8) \|\| bytes` |
| 0x0A | BLOB_END | both | `id(16)` |
| 0x0B | PULL | both | JSON `{"id":"<hex>"}`; send this offer over BLE |
| 0x0C | CANCEL | both | JSON `{"id":"<hex>"}` |

```
Offer = {"id":"<16-byte hex>","kind":"text"|"image"|"file","name":"<file name>","mime":"<type>","size":<bytes>,"sha256":"<b64url>"}
```

### 4.2 Choosing a path

- **Text ≤ 4096 bytes**: inner TEXT over BLE. This is the fast path for the common case.
- **Larger text, images and files**: the sender first makes the blob available.
  - **PC → iPhone**: the PC sends OFFER. The iPhone downloads `GET /v2/blob/<id>` over HTTPS (connect timeout 1.5 s per host, trying the ENDPOINT hosts in order). If that fails, it sends PULL and the PC streams BLOB_START / BLOB_DATA… / BLOB_END over BLE.
  - **iPhone → PC**: the iPhone tries `PUT /v2/blob/<id>` over HTTPS first. If that fails, it streams BLOB_* over BLE.
- BLE blob data chunks are at most 8192 bytes of payload per BLOB_DATA. They are fragmented as in §2.1.
- The BLE fallback is limited to 50 MB per blob. Larger blobs require the LAN.
- The receiver checks `size` and `sha256` before applying anything, then sends ACK.
- The PC sends PING every 60 s while a session is authenticated. The iPhone replies with PONG. This also wakes the iPhone app regularly in the background, so it can flush its outbox.
- The PC sends ENDPOINT after WELCOME and whenever its network addresses change.

## 5. HTTPS API

- TLS 1.2 or 1.3. The PC presents its certificate. The client accepts the connection only when `SHA-256(leaf DER) == certFp`. System trust is ignored.
- HTTP/1.1 with keep-alive. Request headers are limited to 16 KB. Uploads must send `Content-Length`. Chunked uploads are rejected with 411.
- Authentication header:

  ```
  Authorization: CD2 <deviceId hex> <b64url(HMAC(deviceKey, "CD2-HTTP" || deviceId))>
  ```

  The PC compares in constant time and answers 401 otherwise. After 20 failed attempts from one IP within 60 s, that IP is blocked for 5 minutes.

| Method | Path | Answer |
|---|---|---|
| GET | `/v2/ping` | 200 JSON `{"pc":"<pcId hex>"}` |
| GET | `/v2/blob/<id>` | 200 body; headers `Content-Length`, `Content-Type`, `X-CD-Kind`, `X-CD-Name` (percent-encoded), `X-CD-SHA256` (b64url). 404 if unknown or expired. |
| PUT | `/v2/blob/<id>?kind=<kind>&name=<pct>&sha256=<b64url>` | 201 after the body is stored and the hash matches. 400 on mismatch, 413 above 4 GiB. |

The PC streams uploads to a temporary file in the destination folder and moves it into place only after the hash matches. File names are sanitized to their base name with invalid characters removed. Existing files are never overwritten: a ` (2)` suffix is added. Outgoing blobs expire 10 minutes after their offer.

## 6. Test vectors

`protocol/test-vectors.json` contains fixed inputs and expected outputs for every derivation and seal above. Both implementations must pass them in their unit tests.
