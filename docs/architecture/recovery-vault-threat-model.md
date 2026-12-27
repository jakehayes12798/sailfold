# Recovery Vault: threat model and cryptographic design

- Status: Draft, awaiting the owner's approval. None of this is built. It has had no security or legal review, and both are required before release.
- Issue: #153. Context: [crypto architecture](crypto-portfolio-architecture.md).

The vault keeps an encrypted backup of wallet recovery material. It never operates a wallet.

## Assets

- Recovery material: seed phrases, BIP-39 passphrases, private keys, descriptors.
- The recovery secret that unlocks a backup.
- Ciphertext and its metadata (labels and network hints can reveal holdings).
- The client code that handles plaintext.

## Trust boundaries

Only the client on the member's device sees plaintext. The host, its database, backups, the network, the sign-in provider and any AI assistant are untrusted for plaintext. Sailfold is self-hosted, so "the backend" is the household's host, run by its administrator: the design must protect a member from that administrator too.

## The main limit

If the host serves the client code, a compromised or malicious host can serve code that steals the secret. This applies to any web page the gateway serves, and encryption does not fix it.

Proposal: the first version works only in the mobile app, from a signed build the member can trust, and the web app and MCP get no vault. A build made on the same host inherits the host's trust, so who builds and signs the app is part of this decision. This is a deliberate exception to web and MCP parity and would need recording in `docs/mcp-tools.md` and an ADR.

So the claim is: the server cannot decrypt a stored backup, provided the client is genuine. Nothing stronger.

## Threats

| Threat | Mitigation | Residual risk |
|---|---|---|
| Stolen database or backup | Client-side encryption with a high-entropy secret | Metadata is exposed; minimise it |
| Host administrator or database viewer | Only ciphertext stored; vault tables hidden from the viewer | Can delete or withhold backups |
| Malicious client update or dependency | Signed builds, pinned dependencies, few dependencies on the secret path | Not eliminated |
| Account takeover | Fresh sign-in before download or delete; delayed deletion; notify the owner | Attacker gets ciphertext, or destroys it |
| Phishing for the recovery secret | Secret entered only in the restore screen; clear warnings | User can still be tricked |
| Ciphertext swapped or rolled back | Authenticated data binds owner, backup ID, version and format | A full rollback of the store may go unnoticed |
| Compromised or stolen device | Screen lock, no screenshots, no clipboard by default, clear memory where the platform allows | A compromised device sees plaintext |
| Secrets in logs, crashes or telemetry | Plaintext never enters request types; tests with marker secrets check logs and errors | Operating system level capture |
| Sign-in provider compromise | Sign-in never yields a key | Ciphertext access |
| Coercion or inheritance | Not addressed | Out of scope |

## Cryptographic design

Use a maintained library. libsodium is the candidate; its bindings for the mobile app have not been evaluated. The W3C [Web Cryptography](https://www.w3.org/TR/webcrypto-2/) draft did not show Argon2 in the sections read, so a future web client would need another library.

1. Each backup version gets a new random 256-bit data key.
2. Encrypt the material with [XChaCha20-Poly1305](https://doc.libsodium.org/secret-key_cryptography/aead/chacha20-poly1305/xchacha20-poly1305_construction) and a random 192-bit nonce, which libsodium says is safe to choose at random. If AES-256-GCM is used instead, random 96-bit nonces limit one key to 2^32 encryptions ([NIST SP 800-38D](https://nvlpubs.nist.gov/nistpubs/Legacy/SP/nistspecialpublication800-38d.pdf), section 8.3).
3. Authenticated data: format version, algorithm identifiers, household, owner, backup ID, backup version and key derivation parameters.
4. Wrap the data key with a key derived from the recovery secret, using a random salt of at least 16 bytes.
5. Pad the plaintext to fixed sizes so length does not reveal the format.

Recovery secret: the app generates it (at least 128 random bits), the member records it offline and enters it back to confirm. A generated secret of that strength can be expanded with HKDF. It should not look like a BIP-39 phrase, so it is not confused with a wallet seed.

If the owner prefers a member-chosen passphrase, use Argon2id instead. [RFC 9106](https://www.rfc-editor.org/rfc/rfc9106.html) recommends t=3, p=4, 64 MiB for memory-constrained settings; [OWASP's](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) lower minimum is 19 MiB, t=2, p=1. A weak passphrase can still be guessed offline.

Versioning: the envelope names its format and algorithms. Migration and secret rotation happen on the client: decrypt, re-encrypt, upload, then delete the old version.

A BIP-39 [passphrase](https://github.com/bitcoin/bips/blob/master/bip-0039.mediawiki) changes the derived seed, so the backup form asks for it separately and says a phrase alone may not restore the wallet.

## Lifecycle

- Restore on a new device: sign in again, download the ciphertext, enter the recovery secret, decrypt locally. The old device is not needed.
- Host lost: recovery needs a host backup that holds the ciphertext, or a copy of the encrypted backup file the member exported. Offer the export.
- Lost recovery secret: the backup is permanently unreadable. The member acknowledges this at enrolment.
- Lost account: restore the account through sign-in recovery; it does not restore the secret.
- Deletion and revocation: the owner only. Live data is removed; older host backups keep the ciphertext until they expire, and exported copies cannot be recalled. Say so at deletion.
- Access: owner only. No guardian, grant or administrator access.
- Audit: who, when and which backup for create, download and delete; never content.

## Proof the server cannot decrypt

The server receives only the envelope; no request carries the secret or data key; no escrow or support key exists. Tests should assert that the API schema has no such field, that a marker secret never reaches requests, the database or logs, and that decryption with server-held data alone fails. This is evidence about the genuine client, not a guarantee against a replaced one.

## Release gates

An independent security review of the design and implementation, and a legal review of the control model and product claims. Neither has been arranged, and no cost has been estimated.

## Decisions for the owner

1. Build the vault at all? A paper or metal backup, or a password manager, may serve the household better (opinion).
2. Mobile-only for the first version, as proposed?
3. Generated secret only, or allow passphrases?
4. Owner-only access with no inheritance path?
5. Who performs the security and legal reviews, and what may they cost?
