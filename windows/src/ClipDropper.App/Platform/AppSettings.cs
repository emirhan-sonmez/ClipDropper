using System.Security.Cryptography;
using Microsoft.Win32;

namespace ClipDropper.App.Platform;

internal sealed class AppSettings
{
    public const string RootKeyPath = @"Software\ClipDropper\v2";
    private static readonly byte[] Entropy = "ClipDropper.v2.settings"u8.ToArray();

    public byte[] PcId
    {
        get
        {
            if (Read("PcId") is byte[] { Length: 16 } existing)
            {
                return existing;
            }
            var created = RandomNumberGenerator.GetBytes(16);
            Write("PcId", created, RegistryValueKind.Binary);
            return created;
        }
    }

    public byte[]? ProtectedCertificate
    {
        get => Read("Certificate") is byte[] value ? Unprotect(value) : null;
        set
        {
            if (value is null)
            {
                Delete("Certificate");
                return;
            }
            Write("Certificate", Protect(value), RegistryValueKind.Binary);
        }
    }

    public int PreferredPort
    {
        get => Read("Port") is int port and > 0 and < 65536 ? port : 0;
        set => Write("Port", value, RegistryValueKind.DWord);
    }

    public string ReceiveFolder
    {
        get => Read("ReceiveFolder") is string folder && folder.Length > 0 ? folder : AppPaths.DefaultReceiveFolder;
        set => Write("ReceiveFolder", value, RegistryValueKind.String);
    }

    public bool Notifications
    {
        get => ReadFlag("Notifications", true);
        set => WriteFlag("Notifications", value);
    }

    public bool SyncClipboard
    {
        get => ReadFlag("SyncClipboard", true);
        set => WriteFlag("SyncClipboard", value);
    }

    public bool ContextMenu
    {
        get => ReadFlag("ContextMenu", true);
        set => WriteFlag("ContextMenu", value);
    }

    public bool DropZone
    {
        get => ReadFlag("DropZone", false);
        set => WriteFlag("DropZone", value);
    }

    public bool FirstRunDone
    {
        get => ReadFlag("FirstRunDone", false);
        set => WriteFlag("FirstRunDone", value);
    }

    public static byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    public static byte[]? Unprotect(byte[] data)
    {
        try
        {
            return ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException exception)
        {
            AppLog.Instance.Warn("Could not unprotect a stored secret", exception);
            return null;
        }
    }

    private bool ReadFlag(string name, bool fallback) => Read(name) is int value ? value != 0 : fallback;

    private void WriteFlag(string name, bool value) => Write(name, value ? 1 : 0, RegistryValueKind.DWord);

    private static object? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RootKeyPath);
        return key?.GetValue(name);
    }

    private static void Write(string name, object value, RegistryValueKind kind)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RootKeyPath, writable: true);
        key.SetValue(name, value, kind);
    }

    private static void Delete(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RootKeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}
