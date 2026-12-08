import base64, hashlib, hmac, json, sys
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.hkdf import HKDF
from cryptography.hazmat.primitives import hashes


def h(n, seed):
    return hashlib.sha256(seed.encode()).digest()[:n]


def b64u(b):
    return base64.urlsafe_b64encode(b).rstrip(b"=").decode()


def hk(ikm, salt, info, n):
    return HKDF(algorithm=hashes.SHA256(), length=n, salt=salt, info=info).derive(ikm)


def mac(k, m):
    return hmac.new(k, m, hashlib.sha256).digest()


def frag(msg, size):
    chunks = [msg[i:i + size] for i in range(0, len(msg), size)] or [b""]
    return [bytes([1 if i < len(chunks) - 1 else 0]) + c for i, c in enumerate(chunks)]


def sealed(k, counter, inner):
    c = counter.to_bytes(8, "big")
    ct = AESGCM(k).encrypt(b"\x00" * 4 + c, inner, b"\x20" + c)
    return b"\x20" + c + ct


pcId = h(16, "pcId")
deviceId = h(16, "deviceId")
pairSecret = h(32, "pairSecret")
deviceKey = h(32, "deviceKey")
nonceI = h(16, "nonceI")
nonceP = h(16, "nonceP")
certFp = h(32, "certFp")
deviceName = "Emir's iPhone"

proof = mac(pairSecret, b"CD2-PAIR" + pcId + deviceId + nonceI)
pk = hk(pairSecret, nonceI + nonceP, b"CD2-PAIR-KEY", 32)
sealedKey = AESGCM(pk).encrypt(b"\x00" * 12, deviceKey, b"CD2-PAIR-OK" + pcId + deviceId)
auth = mac(deviceKey, b"CD2-AUTH" + deviceId + nonceI + nonceP)
welcome = mac(deviceKey, b"CD2-WELCOME" + deviceId + nonceI + nonceP)
okm = hk(deviceKey, nonceI + nonceP, b"CD2-SESSION", 64)
kI2P, kP2I = okm[:32], okm[32:]
httpTok = mac(deviceKey, b"CD2-HTTP" + deviceId)

text_inner = b"\x01" + "Merhaba dünya 👋".encode()
offer = {"id": h(16, "blob").hex(), "kind": "image", "name": "Screenshot 2026-12-08.png", "mime": "image/png", "size": 123456, "sha256": b64u(h(32, "blobhash"))}
offer_inner = b"\x02" + json.dumps(offer, separators=(",", ":")).encode()
ping_inner = b"\x04"
long_msg = sealed(kP2I, 3, b"\x01" + ("x" * 600).encode())

qr = "clipdropper://pair?v=2&pc=%s&n=%s&s=%s&fp=%s" % (pcId.hex(), "EMIR-PC", b64u(pairSecret), b64u(certFp))

v = {
    "inputs": {"pcId": pcId.hex(), "deviceId": deviceId.hex(), "pairSecret": pairSecret.hex(), "deviceKey": deviceKey.hex(), "nonceI": nonceI.hex(), "nonceP": nonceP.hex(), "certFp": certFp.hex(), "deviceName": deviceName, "pcName": "EMIR-PC"},
    "qr": qr,
    "pair": {"proof": proof.hex(), "pairKey": pk.hex(), "sealedKey": sealedKey.hex(), "pairMessage": (b"\x10" + deviceId + nonceI + proof + deviceName.encode()).hex(), "pairOkMessage": (b"\x11" + nonceP + sealedKey).hex()},
    "auth": {"helloMessage": (b"\x01" + deviceId + nonceI).hex(), "challengeMessage": (b"\x02" + nonceP).hex(), "auth": auth.hex(), "welcome": welcome.hex()},
    "session": {"kI2P": kI2P.hex(), "kP2I": kP2I.hex()},
    "http": {"authorization": "CD2 %s %s" % (deviceId.hex(), b64u(httpTok))},
    "sealed": [
        {"key": "kI2P", "counter": 1, "inner": text_inner.hex(), "message": sealed(kI2P, 1, text_inner).hex()},
        {"key": "kP2I", "counter": 1, "inner": offer_inner.hex(), "message": sealed(kP2I, 1, offer_inner).hex()},
        {"key": "kP2I", "counter": 2, "inner": ping_inner.hex(), "message": sealed(kP2I, 2, ping_inner).hex()},
    ],
    "fragmentation": {"mtu": 185, "chunk": 181, "message": long_msg.hex(), "fragments": [f.hex() for f in frag(long_msg, 181)]},
}
json.dump(v, sys.stdout, indent=2, ensure_ascii=False)
print()
