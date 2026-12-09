using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using YongboOA.Core;
using YongboOA.Core.Api;

namespace YongboOA.App.Platform;

public sealed record SavedLoginCredentials(
    string BaseUrl,
    ApiAuthMode AuthMode,
    string Username,
    string Password);

/// <summary>
/// 基于 Windows DPAPI（CurrentUser 作用域）的本地自动登录凭据保险箱。
/// 密文仅当前 Windows 用户可解密，绝不以明文落盘；退出登录或取消自动登录时立即销毁。
/// </summary>
public static class AutoLoginVault
{
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("YongboOA.AutoLogin.DPAPI.v1");

    public static void Save(SavedLoginCredentials credentials)
    {
        try
        {
            var path = AppPaths.AutoLoginFile;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var plain = JsonSerializer.SerializeToUtf8Bytes(credentials);
            var cipher = Protect(plain);
            if (cipher == null) return;

            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, cipher);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("AutoLoginVault.Save", ex);
        }
    }

    public static bool TryLoad(out SavedLoginCredentials? credentials)
    {
        credentials = null;
        try
        {
            var path = AppPaths.AutoLoginFile;
            if (!File.Exists(path)) return false;

            var cipher = File.ReadAllBytes(path);
            if (cipher.Length == 0) return false;

            var plain = Unprotect(cipher);
            if (plain == null || plain.Length == 0) return false;

            var parsed = JsonSerializer.Deserialize<SavedLoginCredentials>(plain);
            if (parsed == null || string.IsNullOrWhiteSpace(parsed.Username) || string.IsNullOrWhiteSpace(parsed.Password))
                return false;

            credentials = parsed;
            return true;
        }
        catch (Exception ex)
        {
            CrashLogger.Log("AutoLoginVault.TryLoad", ex);
            return false;
        }
    }

    public static void Clear()
    {
        try
        {
            var path = AppPaths.AutoLoginFile;
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("AutoLoginVault.Clear", ex);
        }
    }

    private static byte[]? Protect(byte[] plain)
    {
        var inBlob = CreateBlob(plain);
        var entBlob = CreateBlob(Entropy);
        var outBlob = default(DataBlob);
        try
        {
            if (!CryptProtectData(ref inBlob, "YongboOA", ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
                return null;
            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeInputBlob(inBlob);
            FreeInputBlob(entBlob);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static byte[]? Unprotect(byte[] cipher)
    {
        var inBlob = CreateBlob(cipher);
        var entBlob = CreateBlob(Entropy);
        var outBlob = default(DataBlob);
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
                return null;
            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeInputBlob(inBlob);
            FreeInputBlob(entBlob);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static DataBlob CreateBlob(byte[] data)
    {
        var ptr = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, ptr, data.Length);
        return new DataBlob { cbData = data.Length, pbData = ptr };
    }

    private static void FreeInputBlob(DataBlob blob)
    {
        if (blob.pbData != IntPtr.Zero)
        {
            // 清零敏感内存再释放
            var zeros = new byte[blob.cbData];
            Marshal.Copy(zeros, 0, blob.pbData, blob.cbData);
            Marshal.FreeHGlobal(blob.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
