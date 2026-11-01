namespace Nbfc.BuildingBlocks.Application;

/// <summary>Column-level protection for PAN, bank account numbers and similar identifiers.</summary>
public interface IPiiProtector
{
    byte[] Encrypt(string plaintext);
    string Decrypt(byte[] ciphertext);

    /// <summary>Keyed hash (HMAC-SHA256) of the normalised value, used for uniqueness and lookups.</summary>
    byte[] Hash(string value);
}

public static class Mask
{
    public static string Last4(string value) => value.Length <= 4 ? value : value[^4..];
    public static string Account(string last4) => $"XXXXXX{last4}";
    public static string Mobile(string mobile) => mobile.Length <= 4 ? mobile : $"{new string('X', mobile.Length - 4)}{mobile[^4..]}";
    public static string Email(string email)
    {
        var at = email.IndexOf('@');
        return at <= 1 ? email : $"{email[0]}***{email[at..]}";
    }
}
