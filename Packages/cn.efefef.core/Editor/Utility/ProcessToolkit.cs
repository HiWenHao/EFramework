/*
 * ================================================
 * Describe:        系统进程工具包 —— 跨平台启动外部进程。
 *                  公开 API 收敛为两个函数：
 *                    • RunAsync    非阻塞启动，退出后在主线程回调 ProcessResult（含退出码 / 标准输出 / 标准错误）
 *                    • RunCaptured 阻塞启动并捕获输出，返回 ProcessResult
 * Author:          Alvin8412
 * CreationTime:    2026-07-07 14:42:57
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 18:25:00
 * ScriptVersion:   0.1
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using Path = System.IO.Path;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 系统进程工具包
    /// </summary>
    public static class ProcessToolkit
    {
        /// <summary>
        /// 进程执行结果（仅在等待/捕获模式下有意义）
        /// <para>Process execution result, meaningful only in wait/capture mode.</para>
        /// </summary>
        public sealed class ProcessResult
        {
            /// <summary>进程退出码（0 表示成功）<para>Process exit code (0 = success).</para></summary>
            public int ExitCode;

            /// <summary>标准输出内容<para>Standard output text.</para></summary>
            public string Output = string.Empty;

            /// <summary>标准错误内容<para>Standard error text.</para></summary>
            public string Error = string.Empty;

            /// <summary>是否因超时或取消被终止<para>True if the process was killed due to timeout or cancellation.</para></summary>
            public bool TimedOut;
        }

        /// <summary>
        /// 非阻塞启动外部进程（.sh 脚本自动包裹 shell；.bat/.cmd 直接拒绝）。进程在后台线程等待退出并捕获输出，
        /// 退出后回到主线程调用 <paramref name="onExited"/> 回调（主线程轮询 <see cref="EditorApplication.update"/>，
        /// 注册与注销都在主线程完成），因此回调内可安全调用 <c>AssetDatabase.Refresh()</c> 等必须在主线程执行的 Unity API。
        /// <para>Launch a process without blocking the editor (.sh scripts are wrapped in a shell; .bat/.cmd are rejected).
        /// Waits and drains output on a background thread, then invokes <paramref name="onExited"/> on the main thread
        /// (polled via EditorApplication.update; registration and removal both happen on the main thread),
        /// so it is safe to call Unity APIs such as AssetDatabase.Refresh inside the callback.</para>
        /// </summary>
        /// <param name="command">可执行文件或 .sh 脚本路径；.bat/.cmd 会被拒绝<para>Executable or .sh script path; .bat/.cmd are rejected.</para></param>
        /// <param name="workingDirectory">工作目录，默认当前目录 "."；当目标是脚本且使用默认 "." 时，自动回退到脚本自身所在目录<para>Working directory, "." by default; for script targets using default ".", auto-falls back to the script's own directory.</para></param>
        /// <param name="arguments">命令行参数列表<para>Command-line arguments.</para></param>
        /// <param name="onExited">退出后的回调（在主线程执行，参数为 <see cref="ProcessResult"/>）<para>Callback invoked on the main thread after exit (receives the <see cref="ProcessResult"/>).</para></param>
        /// <param name="showWindow">是否显示命令窗口（仅 Windows 生效；非 Windows 始终隐藏）<para>Show the command window (Windows only; always hidden on other platforms).</para></param>
        /// <param name="timeoutMs">超时毫秒数，-1 表示无限等待；超时后终止整棵进程树<para>Timeout in ms, -1 for infinite wait; the whole process tree is killed on timeout.</para></param>
        /// <param name="cancellationToken">取消令牌；取消时终止整棵进程树，结果的 <see cref="ProcessResult.TimedOut"/> 置 true<para>Cancellation token; cancelling kills the whole process tree and sets <see cref="ProcessResult.TimedOut"/> to true.</para></param>
        public static void RunAsync(string command, string workingDirectory = ".", string[] arguments = null,
            Action<ProcessResult> onExited = null, bool showWindow = false, int timeoutMs = -1,
            CancellationToken cancellationToken = default)
        {
            string message = $"cmd:\n{command}\nargs:\n{string.Join("\n", arguments ?? Array.Empty<string>())}\nwd:\n{workingDirectory}";
            D.Log(LC.Tr(
                "[ ProcessToolkit ] 异步启动进程 RunAsync：\n{0}",
                "[ ProcessToolkit ] Process RunAsync:\n{0}",
                message));
            try
            {
                bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
                // showWindow 只控制窗口是否可见：始终 UseShellExecute=false，不再走 Shell。
                // 手工拼 Arguments 的路径整条删除 —— cmd.exe 会解释 & | > < ^ ( )，拼串防不住注入。
                // showWindow only controls window visibility: always UseShellExecute=false, never a shell.
                // The manual argument-string path is gone entirely: cmd.exe interprets & | > < ^ ( ),
                // so string concatenation cannot prevent injection.
                bool showConsoleWindow = showWindow && isWindows;

                string fileName = NormalizeScriptLaunch(command, isWindows, workingDirectory,
                    out List<string> effectiveArgs, out string effectiveWorkingDir, arguments);

                var info = new ProcessStartInfo
                {
                    FileName = fileName,
                    WorkingDirectory = effectiveWorkingDir,
                    UseShellExecute = false,
                    CreateNoWindow = !showConsoleWindow,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    // 显示窗口分支显式 Normal；隐藏分支 Hidden（CreateNoWindow 也会兜底）。
                    WindowStyle = showConsoleWindow ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden,
                };

                // 始终重定向，统一用 UTF-8 读取，避免中文乱码。
                info.StandardOutputEncoding = Encoding.UTF8;
                info.StandardErrorEncoding = Encoding.UTF8;

                foreach (string argument in effectiveArgs)
                {
                    info.ArgumentList.Add(argument);
                }

                Process process = Process.Start(info);
                if (process == null)
                {
                    D.Error(LC.Tr(
                        "[ ProcessToolkit ] 启动进程失败：{0}",
                        "[ ProcessToolkit ] Failed to start process: {0}",
                        command));
                    onExited?.Invoke(new ProcessResult { ExitCode = -1 });
                    return;
                }

                // 后台线程等待 + 读输出，避免阻塞 Unity 主线程（编辑器工具绝不能卡 UI）。
                // 注意：此处不能用 using 包裹 process，否则方法返回即释放句柄，后台线程读取会抛 ObjectDisposedException。
                // 后台线程只产出结果；EditorApplication 的委托列表不是线程安全的，
                // += / -= 必须留在主线程，因此改为在主线程轮询任务完成后再触发回调。
                Task<ProcessResult> waitTask = Task.Run(() =>
                {
                    int exitCode;
                    string stdout = string.Empty;
                    string stderr = string.Empty;
                    bool timedOut = false;

                    // 取消令牌：取消时终止整棵进程树（与超时同一套终止逻辑）；注册必须释放，否则会泄漏回调。
                    // Cancellation token: killing the whole tree on cancel (same path as timeout);
                    // the registration must be disposed or the callback leaks.
                    CancellationTokenRegistration registration = cancellationToken.CanBeCanceled
                        ? cancellationToken.Register(() => KillProcessTree(process))
                        : default(CancellationTokenRegistration);

                    try
                    {
                        // 始终重定向输出，统一走 ReadOutput（支持超时整树终止）。
                        // Output is always redirected, so always go through ReadOutput (timeout kills the tree).
                        ReadOutput(process, timeoutMs, out stdout, out stderr, out timedOut);
                        exitCode = process.ExitCode;
                    }
                    finally
                    {
                        registration.Dispose();
                        process.Dispose();
                    }

                    return new ProcessResult
                    {
                        ExitCode = exitCode,
                        Output = stdout,
                        Error = stderr,
                        TimedOut = timedOut || cancellationToken.IsCancellationRequested,
                    };
                });

                EditorApplication.CallbackFunction poll = null;
                poll = () =>
                {
                    if (!waitTask.IsCompleted) return;

                    EditorApplication.update -= poll;

                    if (waitTask.IsFaulted || waitTask.IsCanceled)
                    {
                        // 原实现把异常留在无人观察的 Task 里，回调永不触发；这里改为记录并给出失败结果
                        if (waitTask.Exception != null) D.Error(waitTask.Exception);
                        onExited?.Invoke(new ProcessResult { ExitCode = -1 });
                        return;
                    }

                    onExited?.Invoke(waitTask.Result);
                };
                EditorApplication.update += poll;
            }
            catch (Exception e)
            {
                throw new Exception(message, e);
            }
        }

        /// <summary>
        /// 跨平台启动外部进程并捕获标准输出/错误，支持超时。
        /// <para>Cross-platform launcher that captures stdout/stderr and supports timeout.</para>
        /// </summary>
        /// <param name="command">可执行文件路径或命令；.bat/.cmd 会被拒绝<para>Executable path or command; .bat/.cmd are rejected.</para></param>
        /// <param name="workingDirectory">工作目录，默认当前目录 "."<para>Working directory, "." by default.</para></param>
        /// <param name="arguments">命令行参数列表<para>Command-line arguments.</para></param>
        /// <param name="timeoutMs">超时毫秒数，-1 表示无限等待<para>Timeout in ms, -1 for infinite wait.</para></param>
        public static ProcessResult RunCaptured(string command, string workingDirectory = ".",
            string[] arguments = null, int timeoutMs = -1)
        {
            string message =
                $"cmd:\n{command}\nargs:\n{string.Join("\n", arguments ?? Array.Empty<string>())}\nwd:\n{workingDirectory}";
            //D.Log(LC.Tr(
            //    "[ ProcessToolkit ] 捕获输出启动进程 RunCaptured：\n{0}",
            //    "[ ProcessToolkit ] Process RunCaptured:\n{0}",
            //    message));
            try
            {
                bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
                string fileName = NormalizeScriptLaunch(command, isWindows, workingDirectory,
                    out List<string> effectiveArgs, out string effectiveWorkingDir, arguments);

                var info = new ProcessStartInfo
                {
                    FileName = fileName,
                    WorkingDirectory = effectiveWorkingDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };

                foreach (string argument in effectiveArgs)
                {
                    info.ArgumentList.Add(argument);
                }

                using Process process = Process.Start(info);
                if (process == null)
                {
                    D.Error(LC.Tr(
                        "[ ProcessToolkit ] 启动进程失败：{0}",
                        "[ ProcessToolkit ] Failed to start process: {0}",
                        command));
                    return new ProcessResult { ExitCode = -1 };
                }

                ReadOutput(process, timeoutMs, out string stdout, out string stderr, out bool timedOut);
                return new ProcessResult
                {
                    ExitCode = process.ExitCode,
                    Output = stdout,
                    Error = stderr,
                    TimedOut = timedOut,
                };
            }
            catch (Exception e)
            {
                throw new Exception(message, e);
            }
        }

        /// <summary>
        /// 在 PATH 环境变量中查找可执行文件，不实际启动进程（无副作用）。*nix 下额外校验可执行权限。
        /// <para>Resolve an executable from the PATH environment variable without spawning a process. On *nix also checks the exec bit.</para>
        /// </summary>
        private static string FindExecutable(string name)
        {
            // 若已包含目录分隔符，视为完整路径，直接校验存在性。
            if (name.Contains(Path.DirectorySeparatorChar) || name.Contains(Path.AltDirectorySeparatorChar))
            {
                return File.Exists(name) && IsUnixExecutable(name) ? name : null;
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            var dirs = pathEnv.Split(Path.PathSeparator);
            bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var extensions = isWindows
                ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.COM").Split(';')
                : Array.Empty<string>();

            foreach (string rawDir in dirs)
            {
                if (string.IsNullOrEmpty(rawDir)) continue;
                // C06-032：Windows 的 PATH 条目可带引号（"C:\Program Files\x"），Path.Combine 前先剥离
                string dir = rawDir.Trim();
                if (isWindows) dir = dir.Trim('"');
                if (string.IsNullOrEmpty(dir)) continue;

                string full = Path.Combine(dir, name);
                if (extensions.Length == 0)
                {
                    // *nix：需具备可执行权限。
                    if (File.Exists(full) && IsUnixExecutable(full)) return full;
                }
                else
                {
                    if (File.Exists(full)) return full;
                    // Windows：按 PATHEXT 尝试补齐扩展名。
                    foreach (string ext in extensions)
                    {
                        string candidate = full + ext;
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 校验 *nix 下文件是否具备可执行权限（通过 libc 的 access()）；Windows 或非 P/Invoke 可用时直接返回 true。
        /// <para>Check the Unix exec bit via libc access(); returns true on Windows or when P/Invoke is unavailable.</para>
        /// </summary>
        private static bool IsUnixExecutable(string path)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return true;
            try
            {
                return AccessNative(path, 1) == 0;
            }
            catch (DllNotFoundException)
            {
                // C06-032：macOS 上 libc 通常映射失败 → 退到 libSystem.B.dylib 再试一次
                try
                {
                    return AccessNativeLibSystem(path, 1) == 0;
                }
                catch (Exception)
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // P/Invoke 不可用（极少数 *nix 环境）时退化为仅检查文件存在。
                return true;
            }
        }

        [DllImport("libc", EntryPoint = "access")]
        private static extern int AccessNative(string path, int mode);

        [DllImport("libSystem.B.dylib", EntryPoint = "access")]
        private static extern int AccessNativeLibSystem(string path, int mode);

        /// <summary>
        /// 在独立线程读取 stdout/stderr，避免 <c>WaitForExit</c> 重定向死锁，并支持超时整树终止。
        /// <para>Drain stdout/stderr on background threads to avoid redirect deadlock, with optional timeout kill (entire tree).</para>
        /// </summary>
        private static void ReadOutput(Process process, int timeoutMs, out string stdout, out string stderr,
            out bool timedOut)
        {
            // 在独立线程读取，防止主线程 WaitForExit 与子进程写管道相互阻塞；
            // 每个读取线程各自产出完整字符串，不再共享 StringBuilder：
            // 超时后写线程可能仍在跑，主线程同时 ToString() 会与 Append 竞态。
            Task<string> outTask = Task.Run(() =>
            {
                try
                {
                    return process.StandardOutput.ReadToEnd();
                }
                catch
                {
                    /* 进程已被终止时忽略 */
                    return string.Empty;
                }
            });
            Task<string> errTask = Task.Run(() =>
            {
                try
                {
                    return process.StandardError.ReadToEnd();
                }
                catch
                {
                    /* 进程已被终止时忽略 */
                    return string.Empty;
                }
            });

            int ms = timeoutMs < 0 ? -1 : timeoutMs;
            timedOut = !process.WaitForExit(ms);
            if (timedOut)
            {
                // 超时：终止整棵进程树（含派生的子命令），避免僵尸进程。
                KillProcessTree(process);
                // 终止后必须再等一次：调用方随后会读 process.ExitCode，进程尚未退出时会抛 InvalidOperationException。
                // Wait once more after killing: callers read process.ExitCode afterwards, which throws
                // InvalidOperationException while the process has not exited yet.
                try { process.WaitForExit(2000); } catch { /* 进程已消失 / 句柄不可用时忽略 */ }
            }

            try
            {
                Task.WaitAll(new Task[] { outTask, errTask }, 2000);
            }
            catch
            {
                /* 读取线程兜底等待 */
            }

            // 只读已完成任务的结果：Result 在任务完成后不会阻塞，未完成的任务直接给空串
            stdout = outTask.Status == TaskStatus.RanToCompletion ? outTask.Result : string.Empty;
            stderr = errTask.Status == TaskStatus.RanToCompletion ? errTask.Result : string.Empty;
        }

        /// <summary>
        /// 终止进程：优先整棵树终止（.NET 5+ 的 <c>Process.Kill(bool)</c>，通过反射调用以兼容旧运行时），失败回退到仅终止本进程。
        /// <para>Kill a process: prefer entire process tree (.NET 5+ Kill(bool) via reflection for old-runtime compatibility), fall back to self only.</para>
        /// </summary>
        private static void KillProcessTree(Process process)
        {
            try
            {
                MethodInfo killWithTree = typeof(Process).GetMethod("Kill", new[] { typeof(bool) });
                if (killWithTree != null)
                {
                    killWithTree.Invoke(process, new object[] { true });
                    return;
                }
            }
            catch (Exception)
            {
                /* 反射调用失败，回退 */
            }

            try
            {
                process.Kill();
            }
            catch (Exception)
            {
                /* 进程已退出 */
            }
        }

        /// <summary>
        /// 将单个参数用单引号包裹供 *nix shell 解析；内部的单引号用 '\'' 形式转义
        /// <para>Quote one argument with single quotes for a *nix shell; inner quotes are escaped as '\''.</para>
        /// </summary>
        private static string QuoteShellArgument(string argument)
        {
            // 在单引号字符串中无法直接写单引号：先结束引号，补一个转义引号，再重新开启引号。
            string escaped = (argument ?? string.Empty).Replace("'", "'\\''");
            return "'" + escaped + "'";
        }

        /// <summary>
        /// 若目标是 Shell 脚本（.sh），包裹为 bash -c（*nix）；Windows 上沿用历史的 cmd.exe /c 包裹。
        /// .bat/.cmd 直接拒绝（调用方必须显式传 cmd.exe 并自行保证参数安全）。对普通可执行文件完全无影响（原样返回）。
        /// <para>Shell scripts (.sh) are wrapped as bash -c (*nix); on Windows the historical cmd.exe /c wrap is kept.
        /// .bat/.cmd are rejected (callers must pass cmd.exe explicitly and ensure argument safety).
        /// Plain executables are returned unchanged.</para>
        /// </summary>
        /// <param name="command">原始可执行文件或脚本路径<para>Original executable or script path.</para></param>
        /// <param name="isWindows">是否 Windows 平台<para>Whether running on Windows.</para></param>
        /// <param name="workingDirectory">调用方传入的工作目录（用于脚本模式下的回退判断）<para>Caller-supplied working directory (used to decide script-dir fallback).</para></param>
        /// <param name="effectiveArgs">处理后的参数列表（脚本模式下为 /c、-c 等包裹参数）<para>Resolved argument list (wrapped args in script mode).</para></param>
        /// <param name="effectiveWorkingDirectory">实际用于启动的工作目录（脚本 + 默认 "." 时回退到脚本所在目录）<para>Effective working directory (falls back to the script's own dir for scripts using default ".").</para></param>
        /// <param name="arguments">原始附加参数<para>Original extra arguments.</para></param>
        /// <returns>实际用于启动的 FileName（脚本模式为 cmd.exe / bash）<para>Effective FileName to launch (cmd.exe / bash in script mode).</para></returns>
        private static string NormalizeScriptLaunch(string command, bool isWindows, string workingDirectory,
            out List<string> effectiveArgs, out string effectiveWorkingDirectory,
            string[] arguments)
        {
            effectiveWorkingDirectory = workingDirectory;

            if (!IsBatchOrShellScript(command))
            {
                // UseShellExecute=false 时 WorkingDirectory 不参与定位可执行文件（CreateProcess 只在调用方目录 / CWD / PATH 查找），
                // 因此裸名必须先按 workingDirectory 解析为完整路径，否则报“系统找不到指定的文件”。
                string resolvedExecutable = ResolveExecutablePath(command, workingDirectory);
                // 裸名可能被 FindExecutable 按 PATHEXT 补成 .bat/.cmd，必须对解析结果再判一次，否则会绕过下方的拒绝。
                // A bare name may be resolved to .bat/.cmd by FindExecutable via PATHEXT; re-check the resolved
                // path, otherwise it bypasses the rejection below.
                if (IsWindowsBatchScript(resolvedExecutable))
                {
                    throw new ArgumentException(LC.Format("Ptk_BatchScriptRejected", resolvedExecutable), nameof(command));
                }

                effectiveArgs = arguments == null ? new List<string>() : new List<string>(arguments);
                return resolvedExecutable;
            }

            // .bat/.cmd 直接拒绝：它们不是 PE 文件，只能经 cmd.exe /c 执行，而 cmd.exe 会解释
            // & | > < ^ ( ) 等元字符 —— ArgumentList 只保护"目标程序如何切分参数"，保护不了
            // cmd.exe 如何解释整条命令行。调用方必须显式传 cmd.exe 并自行保证参数安全。
            // Reject .bat/.cmd: they are not PE files and can only run through cmd.exe /c, which interprets
            // metacharacters (& | > < ^ ( )); ArgumentList only protects how the target splits arguments,
            // not how cmd.exe interprets the whole command line. Callers must pass cmd.exe explicitly.
            if (IsWindowsBatchScript(command))
            {
                throw new ArgumentException(LC.Format("Ptk_BatchScriptRejected", command), nameof(command));
            }

            // 脚本目标：若调用方使用默认工作目录 "."，回退到脚本自身所在目录。
            // 贴近双击 bat 的行为，避免脚本内相对路径（输入/输出）因 CWD 错位而找不到文件或写错位置。
            // 仅当 command 是带目录的路径时回退；调用方显式传入非 "." 的工作目录时尊重其意图。
            // 该回退对 Shell 执行与非 Shell 执行均生效，保证两种模式下脚本内的相对路径解析一致。
            if (workingDirectory == "." &&
                command.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0)
            {
                effectiveWorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(command)) ?? workingDirectory;
            }

            // 解析为完整路径：UseShellExecute=false 时 WorkingDirectory 不参与定位，裸名必须解析（见非脚本分支说明）。
            string resolvedCommand = ResolveExecutablePath(command, effectiveWorkingDirectory);

            if (isWindows)
            {
                // .bat/.cmd 已在上方拒绝；这里只剩 .sh 在 Windows 上的历史行为（沿用 cmd.exe /c 包裹，未改）。
                // .bat/.cmd are rejected above; only .sh on Windows reaches here (pre-existing cmd.exe /c wrap, unchanged).
                effectiveArgs = new List<string> { "/c", resolvedCommand };
                if (arguments != null) effectiveArgs.AddRange(arguments);
                return FindExecutable("cmd.exe") ?? "cmd.exe";
            }

            // *nix：.sh 需经 shell 执行（直接 exec 要求具备 shebang 与 +x 权限）。包裹为 bash -c "<script> <args>"。
            // 参数是单一 -c 字符串，必须逐项用单引号包裹，否则含空格的参数会被 shell 拆成多个。
            var sb = new StringBuilder(QuoteShellArgument(resolvedCommand));
            if (arguments != null)
            {
                foreach (string argument in arguments)
                {
                    sb.Append(' ');
                    sb.Append(QuoteShellArgument(argument));
                }
            }

            effectiveArgs = new List<string> { "-c", sb.ToString() };
            return FindExecutable("bash") ?? FindExecutable("sh") ?? "sh";
        }

        /// <summary>
        /// 是否为 Windows 批处理脚本（.bat / .cmd）。
        /// <para>Whether the path is a Windows batch script (.bat / .cmd).</para>
        /// </summary>
        private static bool IsWindowsBatchScript(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Equals(".bat", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 将命令解析为可定位的完整路径。当命令是裸名（不含目录分隔符）时，优先在 <paramref name="workingDirectory"/> 中查找，
        /// 其次在 PATH 中查找；均失败则原样返回（交由 CreateProcess / Shell 自行搜索）。
        /// 关键点：<c>UseShellExecute=false</c> 时 <c>ProcessStartInfo.WorkingDirectory</c> 不参与定位可执行文件，
        /// 裸名必须解析为完整路径，否则 CreateProcess 报“系统找不到指定的文件”。
        /// <para>Resolve a command to a locatable full path. For a bare name (no directory separator), prefer
        /// <paramref name="workingDirectory"/> then PATH; if neither finds it, return the name unchanged
        /// (let CreateProcess / Shell search on its own).</para>
        /// </summary>
        private static string ResolveExecutablePath(string command, string workingDirectory)
        {
            // 已含目录分隔符视为相对/绝对路径，直接返回（是否存在交由进程启动器判断）。
            if (command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar))
            {
                return command;
            }

            // 优先：workingDirectory 下是否存在该文件（符合调用方“工作目录即程序所在目录”的意图）。
            string inWorkingDir = Path.Combine(workingDirectory, command);
            if (File.Exists(inWorkingDir))
            {
                return inWorkingDir;
            }

            // 其次：PATH 中查找。
            string fromPath = FindExecutable(command);
            return !string.IsNullOrEmpty(fromPath) ? fromPath : command;
        }

        /// <summary>
        /// 判断路径是否为批处理/Shell 脚本（.bat/.cmd/.sh，大小写不敏感）。
        /// <para>True if the path is a batch/shell script (.bat/.cmd/.sh, case-insensitive).</para>
        /// </summary>
        private static bool IsBatchOrShellScript(string path)
        {
            string ext = Path.GetExtension(path);
            return ext.Equals(".bat", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".sh", StringComparison.OrdinalIgnoreCase);
        }
    }
}