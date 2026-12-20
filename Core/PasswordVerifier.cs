using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MarsV
{
    // Only the protected service state contains this verifier. Never return it in a Reply.
    internal sealed class PasswordVerifier
    {
        private const int Rounds = 600000;
        private const int HmacFlag = 0x8;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public string Salt { get; set; }
        public string Hash { get; set; }

        internal static bool Valid(string password)
        {
            if (String.IsNullOrWhiteSpace(password) || password.Length < 8 || password.Length > 128)
                return false;
            try { Utf8.GetByteCount(password); }
            catch (EncoderFallbackException) { return false; }
            return true;
        }

        internal static PasswordVerifier Create(string password)
        {
            if (!Valid(password)) throw new ArgumentException("密码需要 8 至 128 个字符，不能全为空格。");
            byte[] salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            return new PasswordVerifier {
                Salt = Convert.ToBase64String(salt),
                Hash = Convert.ToBase64String(Derive(password, salt))
            };
        }

        internal bool IsWellFormed()
        {
            return Salt != null && Hash != null &&
                Convert.FromBase64String(Salt).Length == 16 && Convert.FromBase64String(Hash).Length == 32;
        }

        internal bool Verify(string candidate)
        {
            if (!Valid(candidate)) return false;
            byte[] expected = Convert.FromBase64String(Hash);
            byte[] supplied = Derive(candidate, Convert.FromBase64String(Salt));
            int diff = 0;
            for (int i = 0; i < supplied.Length; i++) diff |= supplied[i] ^ expected[i];
            Array.Clear(supplied, 0, supplied.Length);
            return diff == 0;
        }

        // Windows CNG implements PBKDF2-HMAC-SHA256. The state format version fixes the parameters.
        private static byte[] Derive(string password, byte[] salt)
        {
            IntPtr algorithm = IntPtr.Zero;
            byte[] input = Utf8.GetBytes(password);
            try
            {
                byte[] result = new byte[32];
                if (BCryptOpenAlgorithmProvider(out algorithm, "SHA256", null, HmacFlag) != 0 ||
                    BCryptDeriveKeyPBKDF2(algorithm, input, input.Length, salt, salt.Length,
                        Rounds, result, result.Length, 0) != 0)
                    throw new CryptographicException("无法使用 Windows 密码验证组件。");
                return result;
            }
            finally
            {
                Array.Clear(input, 0, input.Length);
                if (algorithm != IntPtr.Zero) BCryptCloseAlgorithmProvider(algorithm, 0);
            }
        }

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string name,
            string provider, int flags);
        [DllImport("bcrypt.dll")]
        private static extern int BCryptDeriveKeyPBKDF2(IntPtr algorithm, byte[] password,
            int passwordLength, byte[] salt, int saltLength, ulong rounds, [Out] byte[] hash,
            int hashLength, int flags);
        [DllImport("bcrypt.dll")]
        private static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm, int flags);
    }
}
