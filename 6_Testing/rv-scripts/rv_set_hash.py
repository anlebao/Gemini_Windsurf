#!/usr/bin/env python3
"""Set PlatformUsers.PasswordHash for an RV account on the ShopERP SQLite DB.

Usage: sudo python3 rv_set_hash.py <email> <hash_file>
Reads the bcrypt hash (must start with $2a$ — BCrypt.Net rejects $2b$) from
<hash_file> and updates the PlatformUsers row. Prints old/new hash prefix.

DB: /var/lib/docker/volumes/vanan_shoperp_data/_data/vanan_shoperp.db
"""
import sqlite3, sys

DB = "/var/lib/docker/volumes/vanan_shoperp_data/_data/vanan_shoperp.db"


def main() -> int:
    if len(sys.argv) != 3:
        print("usage: rv_set_hash.py <email> <hash_file>", file=sys.stderr)
        return 2
    email, hash_file = sys.argv[1], sys.argv[2]
    with open(hash_file) as f:
        new_hash = f.read().strip()
    if not new_hash.startswith("$2a$") and not new_hash.startswith("$2b$"):
        print("hash file does not look like bcrypt", file=sys.stderr)
        return 2

    con = sqlite3.connect(DB)
    cur = con.cursor()
    row = cur.execute(
        "SELECT PasswordHash FROM PlatformUsers WHERE Email = ?", (email,)
    ).fetchone()
    if row is None:
        print("user not found: " + email, file=sys.stderr)
        return 1
    old = row[0]
    cur.execute(
        "UPDATE PlatformUsers SET PasswordHash = ? WHERE Email = ?",
        (new_hash, email),
    )
    con.commit()
    print(f"updated {email}: {old[:12]}... -> {new_hash[:12]}...")
    return 0


if __name__ == "__main__":
    sys.exit(main())
