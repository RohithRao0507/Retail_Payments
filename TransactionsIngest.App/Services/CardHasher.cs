// Handles card number masking before anything gets written to the database.
// We never store the full PAN — only a SHA-256 hash (for comparison) and the last 4 digits
// (for display). This keeps us on the right side of PCI-DSS without any extra libraries.

using System.Security.Cryptography;
using System.Text;

namespace TransactionsIngest.App.Services;

public static class CardHasher
{
    // Produces a 64-character lowercase hex string — deterministic so we can compare hashes across runs
    public static string Hash(string cardNumber)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(cardNumber));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // Grabs the tail of the card number — falls back to the whole string if it's shorter than 4 chars
    public static string Last4(string cardNumber) =>
        cardNumber.Length >= 4 ? cardNumber[^4..] : cardNumber;
}
