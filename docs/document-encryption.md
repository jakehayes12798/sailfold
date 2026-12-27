# Document store encryption

The Gateway and the Pets and Health Lenses can encrypt retained source documents with a shared key. Call recordings and attached photos and videos are always stored encrypted, and are refused until the key is configured. Database references, SHA-256 digests of the original bytes and deduplication keep working. Document metadata stays in PostgreSQL, so keep disk and backup encryption too. Files in `Pending` are plaintext until they are imported.

## Turn it on

1. Stop the Gateway, local Lenses, sync jobs and backups, and take a recoverable backup.
2. Generate 32 random bytes, store their base64 form in Secrets Manager, and keep a way to recover that key that does not depend on this host.
3. Set `GuardianEye:Documents:EncryptionKeySecretId` to the secret's ID for `Sailfold.Gateway`, `Sailfold.Lens.Pets` and `Sailfold.Lens.Health`. For the service, the secret belongs in the [Gateway project](configuration.md#gateway-secrets-access).
4. Encrypt existing files. This checks each database reference and replaces matching plaintext in place; it can be resumed with the same key. For an installed Gateway, set `GUARDIANEYE_GATEWAY_CONFIG` to its settings file first.

   ```powershell
   dotnet run --project Sailfold.Gateway -- --encrypt-document-store
   dotnet run --project Sailfold.Gateway -- --verify-document-store
   ```

   The verify command covers documents, recordings and attachments. Restore any failed file from backup.
5. Reinstall the Gateway, restart the Lenses and jobs, and confirm a synthetic import reads back.
6. Review older plaintext copies (`Processed`, off-host backups, staging) and keep or retire them by your own rules.

## Recovery

Restore the original key before verifying encrypted files. Keep every key that any retained backup needs. There is no key rotation procedure: do not replace the secret's value.
