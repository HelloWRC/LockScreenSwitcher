using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;

namespace LockScreenSwitcher;

internal static class SystemEnvironment
{
    private const string PoliciesSystemKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    internal static string? Check()
    {
        bool uacEnabled = ReadDword("EnableLUA") != 0;
        bool filterAdministratorToken = (ReadDword("FilterAdministratorToken") ?? 0) != 0;

        using var identity = WindowsIdentity.GetCurrent();
        bool isBuiltInAdministrator = IsBuiltInAdministrator(identity.User);
        bool hasUnfilteredElevatedToken = HasUnfilteredElevatedToken(identity.AccessToken);

        return Evaluate(uacEnabled, isBuiltInAdministrator, filterAdministratorToken, hasUnfilteredElevatedToken);
    }

    internal static string? Evaluate(
        bool uacEnabled,
        bool isBuiltInAdministrator,
        bool filterAdministratorToken,
        bool hasUnfilteredElevatedToken)
    {
        var reasons = new List<string>(2);
        if (!uacEnabled)
        {
            reasons.Add("已禁用用户账户控制（UAC）");
        }

        if (isBuiltInAdministrator && !filterAdministratorToken)
        {
            reasons.Add("当前以未受 UAC 筛选的内置 Administrator 账户登录");
        }

        if (reasons.Count > 0)
        {
            return $"当前系统环境不支持设置第三方锁屏：{string.Join("，且", reasons)}。";
        }

        if (hasUnfilteredElevatedToken)
        {
            return "当前系统环境不支持设置第三方锁屏：当前登录会话仍未启用 UAC 令牌筛选，请重启系统后重试。";
        }

        return null;
    }

    internal static bool IsBuiltInAdministrator(SecurityIdentifier? user)
    {
        if (user?.AccountDomainSid is not { } domainSid)
        {
            return false;
        }

        return user == new SecurityIdentifier(WellKnownSidType.AccountAdministratorSid, domainSid);
    }

    private static int? ReadDword(string valueName)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(PoliciesSystemKeyPath);
            return key?.GetValue(valueName) is int value ? value : null;
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static unsafe bool HasUnfilteredElevatedToken(SafeAccessTokenHandle token)
    {
        if (token.IsInvalid || token.IsClosed)
        {
            return false;
        }

        bool addedRef = false;
        try
        {
            token.DangerousAddRef(ref addedRef);
            var handle = new HANDLE(token.DangerousGetHandle());
            TOKEN_ELEVATION_TYPE elevationType = default;
            uint length = 0;
            if (!PInvoke.GetTokenInformation(handle, TOKEN_INFORMATION_CLASS.TokenElevationType,
                &elevationType, (uint)sizeof(TOKEN_ELEVATION_TYPE), &length))
            {
                return false;
            }

            if (elevationType != TOKEN_ELEVATION_TYPE.TokenElevationTypeDefault)
            {
                return false;
            }

            TOKEN_ELEVATION elevation = default;
            if (!PInvoke.GetTokenInformation(handle, TOKEN_INFORMATION_CLASS.TokenElevation,
                &elevation, (uint)sizeof(TOKEN_ELEVATION), &length))
            {
                return false;
            }

            return elevation.TokenIsElevated != 0;
        }
        finally
        {
            if (addedRef)
            {
                token.DangerousRelease();
            }
        }
    }
}
