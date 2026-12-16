/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2023-11-14 11:12:28
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 10:45:00
 * ScriptVersion: 0.1
 * ===============================================
*/

namespace EasyFramework
{
    /// <summary>
    /// FPS 计算中心
    /// <para>FPS calculation center</para>
    /// </summary>
    public sealed class FpsCounter
    {
        // 当前窗口帧数 / Frame count in the current window
        private int _frames;
        // 距下次计算的剩余时间 / Time left until next calculation
        private float _timeLeft;
        // 当前 FPS 值 / Current FPS value
        private float _currentFps;
        // 累计时间 / Accumulated time
        private float _accumulator;
        // 计算间隔 / Calculation interval
        private float _updateInterval;

        /// <summary>
        /// <para>FPS calculation center</para>
        /// FPS 计算中心
        /// </summary>
        /// <param name="updateInterval">计算间隔</param>
        public FpsCounter(float updateInterval)
        {
            if (updateInterval <= 0f)
            {
                D.Error("Update interval is invalid, using default 0.5s.");
                updateInterval = 0.5f; // 不能只报错就 return：否则 _updateInterval=0，每帧都进入计算分支
            }

            _updateInterval = updateInterval;
            Reset();
        }

        /// <summary>
        /// 计算间隔
        /// <para>Calculation interval</para>
        /// </summary>
        public float UpdateInterval
        {
            get
            {
                return _updateInterval;
            }
            set
            {
                if (value <= 0f)
                {
                    D.Error("Update interval is invalid.");
                    return;
                }

                _updateInterval = value;
                Reset();
            }
        }

        /// <summary>
        /// 当前FPS
        /// <para>Current FPS</para>
        /// </summary>
        public float CurrentFps
        {
            get
            {
                return _currentFps;
            }
        }

        public void Update(float realElapseSeconds)
        {
            // C01-029：NaN / 负时间会永久毒化计数器（NaN 累加后 _timeLeft <= 0 永远为 false 的反面：
            // _accumulator 变 NaN 后 _currentFps 恒为 NaN）。非法输入直接丢弃本帧。
            if (float.IsNaN(realElapseSeconds) || realElapseSeconds < 0f)
                return;

            _frames++;
            _accumulator += realElapseSeconds;
            _timeLeft -= realElapseSeconds;

            if (_timeLeft <= 0f)
            {
                _currentFps = _accumulator > 0f ? _frames / _accumulator : 0f;
                _frames = 0;
                _accumulator = 0f;
                // 大卡顿时 _timeLeft 可能仍为负，直接重置以免后续每帧都进入计算分支
                _timeLeft = _updateInterval;
            }
        }

        // 重置计数与累计时间 / Resets counters and accumulated time
        private void Reset()
        {
            _currentFps = 0f;
            _frames = 0;
            _accumulator = 0f;
            _timeLeft = _updateInterval;
        }
    }
}
