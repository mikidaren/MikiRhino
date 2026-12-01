using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Security;

public static class SecretStoreFactory
{
    public static ISecretStore CreateDefault(string secretsDirectory)
    {
        if (OperatingSystem.IsWindows()) return new WindowsDpapiSecretStore(secretsDirectory);
        if (OperatingSystem.IsMacOS()) return new MacOsKeychainSecretStore();
        throw Unsupported("core.secretStoreUnsupported");
    }

    internal static PlatformNotSupportedException Unsupported(string key)
    {
        var error = new PlatformNotSupportedException(I18nCatalog.Get(key));
        error.Data["i18nKey"] = key;
        return error;
    }
}
