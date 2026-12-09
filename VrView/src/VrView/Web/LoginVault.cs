using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using VrView.Core;

namespace VrView;

/// <summary>
/// Saved site logins. Passwords are encrypted (AES-GCM) with a key kept in the phone's Android Keystore,
/// which cannot be read out of it; a backup copied to another phone cannot decrypt them.
/// </summary>
internal static class LoginVault
{
    private const string Store = "AndroidKeyStore", Alias = "vrview.logins";

    public static List<SavedLogin> For(AppSettings settings, string url) => LoginList.Parse(settings.Logins).For(url);

    public static bool Save(AppSettings settings, string url, string user, string password)
    {
        if (Encrypt(password) is not { } secret) return false;
        var list = LoginList.Parse(settings.Logins);
        if (!list.Save(url, user, secret, Java.Lang.JavaSystem.CurrentTimeMillis())) return false;
        settings.Logins = list.ToJson();
        return true;
    }

    public static void Remove(AppSettings settings, SavedLogin login)
    {
        var list = LoginList.Parse(settings.Logins);
        list.Remove(login.Host, login.User);
        settings.Logins = list.ToJson();
    }

    /// <summary>True when this exact user and password are already saved for the site.</summary>
    public static bool IsSaved(AppSettings settings, string url, string user, string password) =>
        For(settings, url).Any(l => l.User == user && Decrypt(l.Secret) == password);

    public static string? Decrypt(string secret)
    {
        try
        {
            byte[] data = Convert.FromBase64String(secret);
            if (data.Length < 13) return null;
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(128, data, 0, 12));
            byte[] plain = cipher.DoFinal(data, 12, data.Length - 12)!;
            return System.Text.Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or FormatException)
        {
            Android.Util.Log.Warn("VrView", "Saved login cannot be read: " + ex.GetType().Name);
            return null;
        }
    }

    private static string? Encrypt(string password)
    {
        try
        {
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.EncryptMode, Key());
            byte[] iv = cipher.GetIV()!;
            byte[] data = cipher.DoFinal(System.Text.Encoding.UTF8.GetBytes(password))!;
            if (iv.Length != 12) return null;
            return Convert.ToBase64String(iv.Concat(data).ToArray());
        }
        catch (Java.Lang.Exception ex)
        {
            Android.Util.Log.Warn("VrView", "Login not saved: " + ex.GetType().Name);
            return null;
        }
    }

    private static IKey Key()
    {
        var store = KeyStore.GetInstance(Store)!;
        store.Load(null);
        if (store.GetKey(Alias, null) is { } key) return key;
        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Store)!;
        generator.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .Build());
        return generator.GenerateKey()!;
    }
}
