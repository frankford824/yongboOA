using Microsoft.UI.Dispatching;

namespace YongboOA.App.Platform;

/// <summary>
/// 线程安全的 WinUI 3 UI 调度器包装：
/// 1) 杜绝跨线程访问 DependencyObject.DispatcherQueue 导致的 RPC_E_WRONG_THREAD；
/// 2) 拦截 DispatcherQueue 回调中的全部异常并写入 CrashLogger，防止 CoreMessagingXP.dll 0xc000027b 闪退。
/// </summary>
public static class UiDispatch
{
    public static void Run(DispatcherQueue? dq, string source, Action action)
    {
        if (dq == null)
        {
            ExecuteSafe(source, action);
            return;
        }

        try
        {
            if (dq.HasThreadAccess)
            {
                ExecuteSafe(source, action);
            }
            else
            {
                dq.TryEnqueue(() => ExecuteSafe(source, action));
            }
        }
        catch (Exception ex)
        {
            CrashLogger.Log($"{source}.Dispatch", ex);
        }
    }

    public static void Enqueue(DispatcherQueue? dq, string source, Action action)
    {
        if (dq == null) return;
        try
        {
            dq.TryEnqueue(() => ExecuteSafe(source, action));
        }
        catch (Exception ex)
        {
            CrashLogger.Log($"{source}.Enqueue", ex);
        }
    }

    private static void ExecuteSafe(string source, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            CrashLogger.Log(source, ex);
        }
    }
}
