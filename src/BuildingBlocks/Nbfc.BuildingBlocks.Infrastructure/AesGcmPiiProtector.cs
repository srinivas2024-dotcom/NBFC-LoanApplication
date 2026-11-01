using System.Security.Cryptography;
using System.Text;
using Nbfc.BuildingBlocks.Application;

namespace Nbfc.BuildingBlocks.Infrastructure;

/// <summary>
/// AES-256-GCM, stored as nonce(12) | tag(16) | ciphertext. Keys come from configuration
/// (a secrets store / KMS in production, never source control).
/// </summary>
internal sealed class AesGcmPiiProtector : IPiiProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _encryptionKey;
    private readonly byte[] _hashKey;

    public AesGcmPiiProtector(string encryptionKeyBase64, string hashKeyBase64)
    {
        _encryptionKey = Convert.FromBase64String(encryptionKeyBase64);
        _hashKey = Convert.FromBase64String(hashKeyBase64);
        if (_encryptionKey.Length != 32) throw new InvalidOperationException("Pii:EncryptionKey must be 32 bytes (base64).");
    }

    public byte[] Encrypt(string plaintext)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[NonceSize + TagSize + data.Length];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_encryptionKey, TagSize);
        aes.Encrypt(nonce, data, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize));
        return output;
    }

    public string Decrypt(byte[] ciphertext)
    {
        var plain = new byte[ciphertext.Length - NonceSize - TagSize];
        using var aes = new AesGcm(_encryptionKey, TagSize);
        aes.Decrypt(ciphertext.AsSpan(0, NonceSize), ciphertext.AsSpan(NonceSize + TagSize), ciphertext.AsSpan(NonceSize, TagSize), plain);
        return Encoding.UTF8.GetString(plain);
    }

    public byte[] Hash(string value) =>
        HMACSHA256.HashData(_hashKey, Encoding.UTF8.GetBytes(value.Trim().ToUpperInvariant()));
}
