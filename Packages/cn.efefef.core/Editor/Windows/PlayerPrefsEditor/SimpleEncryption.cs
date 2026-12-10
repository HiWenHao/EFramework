using System;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Sabresaurus.PlayerPrefsUtilities
{
    /// <summary>
    /// 轻量 PlayerPrefs 混淆工具。<b>注意：使用 ECB 模式 + 源码内默认密钥，仅防止明文直接可见，
    /// 不构成安全边界</b>（相同明文产生相同密文、无认证、密钥随包分发）。
    /// 若需保护敏感数据，请改用带随机 IV 与 HMAC 的方案并提供独立密钥，同时迁移已有存档。
    /// <para>Lightweight PlayerPrefs obfuscation. ECB + bundled default key hides plain text only; NOT a security boundary.</para>
    /// </summary>
    /// <remarks>
    /// 类型名与 <c>Encrypt*</c> / <c>SetEncrypted*</c> 方法名是历史命名，语义上是混淆而非加密；
    /// 保留原名只为不破坏公共 API 与已存档数据的读写路径。
    /// </remarks>
    public static class SimpleEncryption
    {
        // IMPORTANT: Make sure to change this key for each project you use this encryption in to help secure your
        // encrypted values. This key must be exactly 32 bytes (256 bit).
        private static byte[] _key =
        {
            58, 123, 106, 37, 54, 106, 63, 69, 58, 116, 35, 125, 71, 49, 48, 109, 77, 37, 57, 104, 112, 53, 83, 61, 37, 125, 50, 44, 89, 50, 54, 67
        };

        private static bool _customKeyApplied = false;
        
        // Cache the encryption provider
        private static RijndaelManaged _provider = null;

        public static bool IsCustomKeyApplied
        {
            get { return _customKeyApplied; }
        }

        /// <summary>
        /// 以字符串形式设置自定义密钥（必须正好 32 个 ASCII 字符）。
        /// <para>Sets a custom key from a string (must be exactly 32 ASCII characters).</para>
        /// </summary>
        /// <remarks>
        /// 按 ASCII 取字节：非 ASCII 字符会被静默替换为 '?'，导致不同密钥得到相同字节序列，
        /// 自定义密钥请只用 ASCII 字符。这只提高明文窥视门槛，不构成安全边界。
        /// </remarks>
        public static void SetCustomKey(string keyString)
        {
            SetCustomKey(Encoding.ASCII.GetBytes(keyString));
        }
        
        public static void SetCustomKey(byte[] key)
        {
            if (key.Length != 32)
            {
                throw new ArgumentException("Key must be exactly 32 bytes long (256 bit)");
            }

            SimpleEncryption._key = key;

            _customKeyApplied = true;
            
            // Make sure the encryption provider is set using the correct key
            SetupProvider();
        }

        private static void SetupProvider()
        {
            // Create a new encryption provider
            _provider = new RijndaelManaged();

            _provider.Key = _key;

            // Ensure that the same data is always encrypted the same way when used with the same key
            _provider.Mode = CipherMode.ECB;
        }

        /// <summary>
        /// Encrypts the specified string using the key stored in SimpleEncryption and returns the encrypted result
        /// </summary>
        public static string EncryptString(string sourceString)
        {
            if (_provider == null)
            {
                // Encryption provider hasn't been set up yet, so set it up
                SetupProvider();
            }

            // ICryptoTransform 实现 IDisposable，用 using 释放其持有的非托管资源
            byte[] outputBytes;
            using (ICryptoTransform encryptor = _provider.CreateEncryptor())
            {
                // Convert the source string into bytes to be encrypted
                byte[] sourceBytes = Encoding.UTF8.GetBytes(sourceString);

                // Encrypt the bytes using the encryptor we just created
                outputBytes = encryptor.TransformFinalBlock(sourceBytes, 0, sourceBytes.Length);
            }

            // Convert the encrypted bytes into a Base 64 string, so we can safely represent them as a string and return
            // that string
            return Convert.ToBase64String(outputBytes);
        }

        /// <summary>
        /// Decrypts the specified string from its specified encrypted value into the returned decrypted value using the
        /// key stored in SimpleEncryption
        /// </summary>
        public static string DecryptString(string sourceString)
        {
            if (_provider == null)
            {
                // Encryption provider hasn't been set up yet, so set it up
                SetupProvider();
            }

            byte[] outputBytes;
            using (ICryptoTransform decryptor = _provider.CreateDecryptor())
            {
                // Convert the base 64 string representing the encrypted bytes back into an array of encrypted bytes
                byte[] sourceBytes = Convert.FromBase64String(sourceString);

                // Use the decryptor we just created to decrypt those bytes
                outputBytes = decryptor.TransformFinalBlock(sourceBytes, 0, sourceBytes.Length);
            }

            // Turn the decrypted bytes back into the decrypted string and return it
            return Encoding.UTF8.GetString(outputBytes);
        }

        /// <summary>
        /// Encrypts the specified float value and returns an encrypted string
        /// </summary>
        public static string EncryptFloat(float value)
        {
            // Convert the float into its 4 bytes
            byte[] bytes = BitConverter.GetBytes(value);

            // Represent those bytes as a base 64 string
            string base64 = Convert.ToBase64String(bytes);

            // Return the encrypted version of that base 64 string
            return SimpleEncryption.EncryptString(base64);
        }

        /// <summary>
        /// Encrypts the specified int value and returns an encrypted string
        /// </summary>
        public static string EncryptInt(int value)
        {
            // Convert the int value into its 4 bytes
            byte[] bytes = BitConverter.GetBytes(value);

            // Represent those bytes as a base 64 string
            string base64 = Convert.ToBase64String(bytes);

            // Return the encrypted version of that base 64 string
            return SimpleEncryption.EncryptString(base64);
        }

        /// Encrypts the specified bool value and returns an encrypted string
        /// </summary>
        public static string EncryptBool(bool value)
        {
            // Convert the bool value into its 4 bytes
            byte[] bytes = BitConverter.GetBytes(value);

            // Represent those bytes as a base 64 string
            string base64 = Convert.ToBase64String(bytes);

            // Return the encrypted version of that base 64 string
            return SimpleEncryption.EncryptString(base64);
        }

        /// <summary>
        /// Decrypts the encrypted string representing a float into the decrypted float
        /// </summary>
        public static float DecryptFloat(string sourceString)
        {
            // Decrypt the encrypted string
            string decryptedString = SimpleEncryption.DecryptString(sourceString);

            // Convert the decrypted Base 64 representation back into bytes
            byte[] bytes = Convert.FromBase64String(decryptedString);

            // Turn the bytes back into a float and return it
            return BitConverter.ToSingle(bytes, 0);
        }

        /// <summary>
        /// Decrypts the encrypted string representing an int into the decrypted int
        /// </summary>
        public static int DecryptInt(string sourceString)
        {
            // Decrypt the encrypted string
            string decryptedString = SimpleEncryption.DecryptString(sourceString);

            // Convert the decrypted Base 64 representation back into bytes
            byte[] bytes = Convert.FromBase64String(decryptedString);

            // Turn the bytes back into a int and return it
            return BitConverter.ToInt32(bytes, 0);
        }

        /// <summary>
        /// Decrypts the encrypted string representing a bool into the decrypted bool
        /// </summary>
        public static bool DecryptBool(string sourceString)
        {
            // Decrypt the encrypted string
            string decryptedString = SimpleEncryption.DecryptString(sourceString);

            // Convert the decrypted Base 64 representation back into bytes
            byte[] bytes = Convert.FromBase64String(decryptedString);

            // Turn the bytes back into a bool and return it
            return BitConverter.ToBoolean(bytes, 0);
        }
    }
}
