/*
 * ================================================
 * Describe:      GM 会话：单会话内的注册表、串行执行、取消与审计。
 * Author:        Alvin8412
 * CreationTime:  2026-11-24
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 16:05:00
 * Version:       0.1
 * ===============================================
 */

#if UNITY_EDITOR || DEVELOPMENT_BUILD

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace EasyFramework.GameMaster
{
    /// <summary>
    /// GM 单会话状态：持有命令注册表与执行状态，由 <see cref="GameMasterManager"/> 在 Init 时创建、Quit 时释放。
    /// <para>Single GM session state: holds the command registry and execution state; created on Init and disposed on
    /// Quit by <see cref="GameMasterManager"/>.</para>
    /// </summary>
    internal sealed class GmSession
    {
        #region 常量

        // 日志前缀 / Log prefix
        private const string LogTag = "[ GM ] ";

        // 稳定 ID 正则：以字母/下划线开头，仅字母数字下划线点 / Stable ID regex: starts with a letter or underscore, then only letters, digits, underscores and dots
        private static readonly System.Text.RegularExpressions.Regex IdPattern = new("^[A-Za-z_][A-Za-z0-9_.]*$");

        // 空参数文本 / Empty argument text
        private const string EmptyArgs = "";

        #endregion

        #region 类型

        // 命令条目：元数据 + 委托 / Command entry: metadata + delegate
        private sealed class Entry
        {
            // 命令元数据 / Command metadata
            internal GmCommandInfo Info;

            // 执行委托 / Execution delegate
            internal GmCommandDelegate Execute;
        }

        #endregion

        #region 字段

        // 注册表：稳定 ID -> 命令条目（保序由 List 负责）/ Registry: stable ID -> entry (ordering kept by the List)
        private readonly List<Entry> _entries = new List<Entry>();

        // ID -> 索引，用于幂等覆盖与查找 / ID -> index, for idempotent overwrite and lookup
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>();

        // 执行历史（ID + 结果）/ Execution history (ID + result)
        // U07-03：历史上限（环形丢弃最旧），避免长时间运行 + 高频命令时无界增长
        private const int MaxHistoryCount = 200;
        private readonly List<GmResult> _history = new List<GmResult>();

        // 会话取消令牌源（Quit 后为 null，作为代际守卫）/ Session cancellation token source (null after Quit, acts as a generation guard)
        private CancellationTokenSource _sessionCts = new CancellationTokenSource();

        // CancelAll 退役的 CTS：在途命令可能仍持有其 Token，不能立即 Dispose，统一留到会话 Dispose 时释放。
        // CTSes retired by CancelAll: in-flight commands may still hold their Tokens, so they cannot be disposed immediately; all released together at session Dispose.
        private readonly List<CancellationTokenSource> _retiredCts = new List<CancellationTokenSource>();

        // 是否正在执行（重入保护；只影响本会话）/ Whether an execution is in flight (re-entry guard; scoped to this session only)
        private bool _running;

        #endregion

        #region 属性

        /// <summary> 会话是否存活。<para>Whether the session is alive.</para> </summary>
        internal bool IsAlive => _sessionCts != null;

        #endregion

        #region 公开（包内）方法

        /// <summary>
        /// 注册或覆盖一条命令（幂等，支撑域重载后的重新注册）。
        /// <para>Registers or replaces a command (idempotent, supports re-registration after domain reload).</para>
        /// </summary>
        /// <param name="id">稳定 ID。<para>Stable ID.</para></param>
        /// <param name="display">显示名原文。<para>Literal display name.</para></param>
        /// <param name="risk">风险等级。<para>Risk level.</para></param>
        /// <param name="execute">执行委托。<para>Execution delegate.</para></param>
        /// <param name="paramHint">参数提示文本。<para>Argument hint text.</para></param>
        /// <param name="section">面板分区名。<para>Panel section name.</para></param>
        internal void Register(string id, string display, GmRisk risk,
            GmCommandDelegate execute, string paramHint, string section)
        {
            if (string.IsNullOrEmpty(id) || !IdPattern.IsMatch(id))
            {
                D.Warning(LogTag + "Register rejected: invalid id: " + id);
                return;
            }

            if (string.IsNullOrEmpty(display))
            {
                D.Warning(LogTag + "Register rejected: empty display name for " + id);
                return;
            }

            if (execute == null)
            {
                D.Warning(LogTag + "Register rejected: null delegate for " + id);
                return;
            }

            var entry = new Entry
            {
                Info = new GmCommandInfo(id, display, risk, paramHint, section),
                Execute = execute,
            };

            if (_index.TryGetValue(id, out int existing))
                _entries[existing] = entry;
            else
            {
                _index[id] = _entries.Count;
                _entries.Add(entry);
            }
        }

        /// <summary>
        /// 移除一条命令。
        /// <para>Removes a command.</para>
        /// </summary>
        /// <param name="id">命令 ID。<para>Command ID.</para></param>
        /// <returns>是否移除成功。<para>Whether removal succeeded.</para></returns>
        internal bool Remove(string id)
        {
            if (!IsAlive || !_index.TryGetValue(id, out int at)) return false;
            _entries.RemoveAt(at);
            RebuildIndex();
            return true;
        }

        /// <summary>
        /// 执行单条命令（串行，带统一取消与异常隔离）。
        /// <para>Executes a command serially with unified cancellation and exception isolation.</para>
        /// </summary>
        /// <param name="id">命令 ID。<para>Command ID.</para></param>
        /// <param name="args">参数原始文本。<para>Raw argument text.</para></param>
        /// <returns>执行结果。<para>Execution result.</para></returns>
        internal async UniTask<GmResult> Run(string id, string args)
        {
            if (_running) return new GmResult(id, false, "Busy");

            Entry entry = Find(id);
            if (entry == null) return new GmResult(id, false, "NotFound");

            _running = true;
            try
            {
                return await RunOne(entry, args);
            }
            finally
            {
                // 只清本会话标志，不影响其它会话
                _running = false;
            }
        }

        /// <summary>
        /// 按注册顺序执行全部命令（严格串行）。
        /// <para>Executes all commands in registration order, strictly serially.</para>
        /// </summary>
        /// <returns>执行结果列表。<para>Execution result list.</para></returns>
        internal async UniTask<List<GmResult>> RunAll()
        {
            var results = new List<GmResult>();
            if (_running)
            {
                results.Add(new GmResult(string.Empty, false, "Busy"));
                return results;
            }

            _running = true;
            try
            {
                // 先快照 ID 列表，避免命令内 Register 追加导致本轮被新命令污染（只执行开始时已注册的一批）。
                // U07-13：注意是按 ID 重新 Find 取当前委托——若命令内 Register 覆盖了后续某个 ID，
                // 本轮会执行覆盖后的新委托（这是当前设计，不是快照冻结委托）；如需冻结委托需另改语义。
                var batch = GetInfos();
                foreach (var gmCommandInfo in batch)
                {
                    Entry entry = Find(gmCommandInfo.Id);
                    if (entry == null) continue;

                    GmResult result = await RunOne(entry, EmptyArgs);
                    results.Add(result);
                }
            }
            finally
            {
                _running = false;
            }

            return results;
        }

        /// <summary>
        /// 取消本会话全部命令。
        /// <para>Cancels all commands in this session.</para>
        /// </summary>
        internal void CancelAll()
        {
            var current = _sessionCts;
            if (current == null) return;

            // U07-02：空闲时（无在途命令）直接返回——原实现每次点击 CancelAll 都退役一个 CTS，
            // 反复点击无界增长且这些 CTS 要等到会话 Dispose 才释放。
            // 只有真有在途命令时才需要 Cancel + 换源
            if (!_running)
                return;

            // 只取消"当前在途"命令：取消后立即换一个新 CTS 供后续命令使用。
            // 原实现永久 Cancel 同一个 CTS，导致 CancelAll 之后所有命令恒被取消。
            if (!current.IsCancellationRequested)
            {
                current.Cancel();
                _retiredCts.Add(current);
                _sessionCts = new CancellationTokenSource();
            }
        }

        /// <summary>
        /// 获取命令元数据快照（不含委托）。
        /// <para>Gets a snapshot of command metadata, without delegates.</para>
        /// </summary>
        /// <returns>元数据列表。<para>Metadata list.</para></returns>
        internal List<GmCommandInfo> GetInfos()
        {
            var snapshot = new List<GmCommandInfo>(_entries.Count);
            foreach (var entry in _entries)
                snapshot.Add(entry.Info);

            return snapshot;
        }

        /// <summary>
        /// 获取执行历史快照。
        /// <para>Gets a snapshot of the execution history.</para>
        /// </summary>
        /// <returns>结果列表。<para>Result list.</para></returns>
        internal List<GmResult> GetHistory()
        {
            var snapshot = new List<GmResult>(_history.Count);
            snapshot.AddRange(_history);
            return snapshot;
        }

        /// <summary>
        /// 会话收尾：先取消、再清表、再释放 CTS；不重置 _running（旧会话自行持有）。
        /// <para>Disposes the session: cancel, clear tables, dispose CTS; _running is left as-is.</para>
        /// </summary>
        internal void Dispose()
        {
            if (_sessionCts is { IsCancellationRequested: false })
                _sessionCts.Cancel();

            _entries.Clear();
            _index.Clear();
            _history.Clear();
            _sessionCts?.Dispose();
            _sessionCts = null;
            foreach (var retired in _retiredCts)
                retired.Dispose();
            _retiredCts.Clear();
        }

        #endregion

        #region 私有方法

        // 执行单条命令：统一 attach 取消令牌，命令作者无需关心 / Executes one command: attaches the cancellation token uniformly so command authors need not care
        private async UniTask<GmResult> RunOne(Entry entry, string args)
        {
            string id = entry.Info.Id;
            // 本会话 CTS 先取局部：Quit 置空后仍能安全构建 linked。
            // 会话已 Dispose 时 _sessionCts 为 null，此时不应再执行命令（原实现直接 .Token 会 NRE）。
            CancellationTokenSource sessionCts = _sessionCts;
            if (sessionCts == null)
            {
                var canceled = new GmResult(id, false, "Session disposed", args);
                return canceled;
            }

            CancellationTokenSource linked;
            try
            {
                // 取局部引用与 Dispose 之间存在竞态：若 CTS 刚被释放，取 Token 会抛 ObjectDisposedException
                linked = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
            }
            catch (ObjectDisposedException)
            {
                var canceled = new GmResult(id, false, "Session disposed", args);
                return canceled;
            }

            using (linked)
            {
                var context = new GmCommandContext(args, linked.Token);
                try
                {
                    // 关键：统一 attach，取消能真正中断整条 await 链
                    await entry.Execute(context).AttachExternalCancellation(linked.Token);
                    var ok = new GmResult(id, true, null, args);
                    AddHistory(ok);
                    return ok;
                }
                catch (OperationCanceledException) when (linked.IsCancellationRequested)
                {
                    var canceled = new GmResult(id, false, "Canceled", args);
                    AddHistory(canceled);
                    return canceled;
                }
                catch (Exception e)
                {
                    D.Exception(LogTag + "Command failed: " + id + " -> " + e.Message);
                    var failed = new GmResult(id, false, e.Message, args);
                    AddHistory(failed);
                    return failed;
                }
            }
        }

        // 会话已释放后不再写入历史（守卫读本会话 CTS，杜绝写入新会话）/ No history writes after the session is disposed (guard reads this session's CTS, preventing writes into a new session)
        private void AddHistory(GmResult result)
        {
            if (_sessionCts == null) return;
            // U07-03：环形丢弃最旧，避免高频命令时 _history 无界增长
            if (_history.Count >= MaxHistoryCount)
                _history.RemoveAt(0);
            _history.Add(result);
        }

        // 按 ID 查找条目 / Finds an entry by ID
        private Entry Find(string id)
        {
            if (!_index.TryGetValue(id, out int at)) return null;
            return at >= 0 && at < _entries.Count ? _entries[at] : null;
        }

        // 移除后重建索引 / Rebuilds the index after a removal
        private void RebuildIndex()
        {
            _index.Clear();
            for (int i = 0; i < _entries.Count; i++)
                _index[_entries[i].Info.Id] = i;
        }

        #endregion
    }
}

#endif