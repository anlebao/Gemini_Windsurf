#!/usr/bin/env python3
"""Mint a SystemAdmin HS256 JWT on the gateway box (no external deps).

Reads JWT_SECRET_KEY from /opt/vanan/.env.gateway and prints a JWT to stdout.
Claims match 2_Gateway/Program.cs JwtBearer validation:
  iss=VanAnShopERP, aud=VanAnApi, sub=<random guid> (unknown user -> tv check skipped),
  role via long-form ClaimTypes.Role URI = SystemAdmin, exp = now+30m.
"""
import base64, hashlib, hmac, json, re, sys, time, uuid

ENV_PATH = "/opt/vanan/.env.gateway"
ROLE_URI = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role"


def b64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def main() -> int:
    secret = None
    issuer = "VanAnShopERP"
    audience = "VanAnApi"
    with open(ENV_PATH) as f:
        for line in f:
            m = re.match(r"^\s*([A-Za-z_0-9]+)\s*=\s*(.*)\s*$", line)
            if not m:
                continue
            k, v = m.group(1), m.group(2).strip().strip('"').strip("'")
            if k == "JWT_SECRET_KEY":
                secret = v
            elif k in ("JWT_ISSUER", "Jwt__Issuer"):
                issuer = v
            elif k in ("JWT_AUDIENCE", "Jwt__Audience"):
                audience = v
    if not secret:
        print("JWT_SECRET_KEY not found in " + ENV_PATH, file=sys.stderr)
        return 1

    now = int(time.time())
    header = {"alg": "HS256", "typ": "JWT"}
    payload = {
        "iss": issuer,
        "aud": audience,
        "sub": str(uuid.uuid4()),
        ROLE_URI: "SystemAdmin",
        "iat": now,
        "nbf": now - 5,
        "exp": now + 1800,
    }
    signing_input = b64url(json.dumps(header, separators=(",", ":")).encode()) + "." \
        + b64url(json.dumps(payload, separators=(",", ":")).encode())
    sig = hmac.new(secret.encode(), signing_input.encode(), hashlib.sha256).digest()
    print(signing_input + "." + b64url(sig))
    return 0


if __name__ == "__main__":
    sys.exit(main())
