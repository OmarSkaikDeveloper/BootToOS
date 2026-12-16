using System;
using System.Security.Cryptography;

namespace BootToOS.Security
{
    /// <summary>
    /// PBKDF2-SHA256 hashing, constant-time verification, and brute-force lockout calculations for lock-screen PINs.
    /// </summary>
    internal static class PinSecurity
    {
        public const int Iterations = 120_000;
        public const int SaltSizeBytes = 16;
        public const int HashSizeBytes = 32;
        // New PINs need at least 6 characters. PINs set by older versions (4–5 characters) keep working,
        // because the length is only enforced when a PIN is set, not when it is verified.
        public const int MinPinLength = 6;
        public const int MaxPinLength = 64;

        public static bool IsAcceptableNewPin(string? pin)
        {
            return !string.IsNullOrEmpty(pin) && pin.Length >= MinPinLength && pin.Length <= MaxPinLength;
        }

        public static (string HashBase64, string SaltBase64) HashPin(string pin)
        {
            if (!IsAcceptableNewPin(pin))
                throw new ArgumentException($"PIN length must be between {MinPinLength} and {MaxPinLength} characters.");

            byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, HashSizeBytes);

            try
            {
                return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(hash);
            }
        }

        public static bool VerifyPin(string candidatePin, string? storedHashBase64, string? storedSaltBase64)
        {
            if (string.IsNullOrEmpty(candidatePin) ||
                string.IsNullOrWhiteSpace(storedHashBase64) ||
                string.IsNullOrWhiteSpace(storedSaltBase64))
            {
                return false;
            }

            byte[] expectedHash;
            byte[] salt;
            try
            {
                expectedHash = Convert.FromBase64String(storedHashBase64);
                salt = Convert.FromBase64String(storedSaltBase64);
            }
            catch
            {
                return false;
            }

            if (expectedHash.Length != HashSizeBytes || salt.Length != SaltSizeBytes)
                return false;

            byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(candidatePin, salt, Iterations, HashAlgorithmName.SHA256, HashSizeBytes);
            try
            {
                return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(actualHash);
                CryptographicOperations.ZeroMemory(expectedHash);
            }
        }

        public static TimeSpan GetLockoutDuration(int failedAttempts)
        {
            if (failedAttempts < 5)
                return TimeSpan.Zero;
            if (failedAttempts < 8)
                return TimeSpan.FromSeconds(30);
            if (failedAttempts < 10)
                return TimeSpan.FromMinutes(2);
            // Keep growing after many failures, so even an old 4-digit PIN cannot be guessed in a few days.
            if (failedAttempts < 15)
                return TimeSpan.FromMinutes(5);
            if (failedAttempts < 20)
                return TimeSpan.FromMinutes(15);
            return TimeSpan.FromHours(1);
        }
    }
}
