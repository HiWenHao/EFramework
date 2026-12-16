/*
 * ================================================
 * Describe:      This script is used to help other managers.
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2022-07-15 10:43:32
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 16:30:00
 * Version:       0.1
 * ===============================================
 */

using System;
using System.IO;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Managers
{
    /// <summary>
    /// To help other managers.
    /// <para>工具管理器</para>
    /// </summary>
    [Manager(Order = 99500)]
    public class ToolManager : ISingleton
    {
        // 屏幕中心半距：动态计算以响应分辨率变化（旧实现仅 Init 算一次，改分辨率后鼠标坐标失准）
        // Screen half-extent: computed dynamically to follow resolution changes (the old version computed it once in Init, so mouse coords drifted after resolution changes)
        private static Vector3 ScreenHalf => new(Screen.width / 2.0f, Screen.height / 2.0f, 0.0f);

        void ISingleton.Init()
        {
        }

        void ISingleton.Quit()
        {
        }

        #region Related to find.  查找相关

        /// <summary>
        /// Recursive search transform with name. 
        /// <para>根据名字递归查找</para>
        /// </summary>
        /// <param name="parent">Want to find object`s parent. 
        /// <para>想要查找物体的父级</para></param>
        /// <param name="name">object name. 
        /// <para>对象名字</para></param>
        /// <returns>Get the find object.
        /// <para>获取查找对象</para></returns>
        public Transform Find(Transform parent, string name)
        {
            Transform target = parent.Find(name);
            if (target)
                return target;

            for (int i = 0; i < parent.childCount; i++)
            {
                target = Find(parent.GetChild(i), name);

                if (target != null)
                    return target;
            }

            return target;
        }

        /// <summary>
        /// Recursive search transform with name. 
        /// <para>根据名字递归查找类型</para>
        /// </summary>
        /// <typeparam name="T">The component type with T. 
        /// <para>T类型组件</para></typeparam>
        /// <param name="parent">Want to find object`s parent. 
        /// <para>想要查找物体的父级</para></param>
        /// <param name="name">object name. 
        /// <para>对象名字</para></param>
        /// <returns>Get the component with type of T. 
        /// <para> 获取T类型的对象</para></returns>
        public T Find<T>(Transform parent, string name) where T : Component
        {
            Transform target = parent.Find(name);
            T component = null;
            // target 在递归中会被反复覆盖，须用独立变量记录是否曾找到同名对象。
            // target is overwritten during recursion; track "ever found" separately for accurate logging.
            bool found = false;
            if (target)
            {
                found = true;
                if (target.TryGetComponent(out component))
                    return component;
            }

            for (int i = 0; i < parent.childCount; i++)
            {
                target = Find(parent.GetChild(i), name);

                if (target)
                {
                    found = true;
                    if (target.TryGetComponent(out component))
                        return component;
                }
            }

            if (found && !component)
                D.Error($"The object of name:{name} has been found, but the type of {typeof(T)} component not found. ");
            else if (!found)
                D.Error($"The object of name:{name} has been not found.");
            return component;
        }

        #endregion

        #region Related to audio. 音频相关

        /// <summary>
        /// Audio clip to byte stream data (16-bit PCM WAV with header).
        /// <para>音频文件转字节流数据（带 WAV 头的 16 位 PCM，含采样率/声道信息）</para>
        /// </summary>
        /// <param name="clip">Audio clip data<para>音频数据</para></param>
        /// <returns>The byte[] for audio clip, including a 44-byte WAV header.
        /// <para>音频的字节数据，含 44 字节 WAV 头</para></returns>
        /// <remarks>
        /// 原实现只写裸 PCM 样本，重建时无法得知采样率与声道；改为复用 AudioClipToByteArray 输出完整 WAV。
        /// <para>The former implementation emitted raw PCM samples only, losing sample rate and channels; now delegates to AudioClipToByteArray.</para>
        /// </remarks>
        public byte[] AudioClipToBytes(AudioClip clip)
        {
            return AudioClipToByteArray(clip);
        }

        /// <summary>
        ///  Byte stream data to audio clip.
        ///  <para>字节流数据转音频文件</para>
        /// </summary>
        /// <param name="data">The byte stream, either a WAV file or raw 16-bit PCM (16kHz, mono).
        /// <para>字节流数据，可为 WAV 文件或裸 16 位 PCM（16kHz、单声道）</para></param>
        /// <returns>AudioClip.<para>音频数据</para></returns>
        /// <remarks>
        /// WAV 数据直接使用头中的采样率与声道；裸 PCM 保留旧签名默认值，可用重载显式指定。
        /// <para>WAV data uses the header's sample rate and channels; raw PCM keeps legacy defaults, use the overload to specify them.</para>
        /// </remarks>
        public AudioClip BytesToAudioClip(byte[] data)
        {
            if (IsWavData(data))
                return ByteArrayToAudioClip(data, "audioClip");
            return BytesToAudioClip(data, 16000, 1);
        }

        /// <summary>
        /// Raw 16-bit PCM byte stream to audio clip with explicit format.
        /// <para>裸 16 位 PCM 字节流按指定采样率与声道转音频文件</para>
        /// </summary>
        /// <param name="data">Raw 16-bit PCM byte stream (interleaved).<para>裸 16 位 PCM 字节流（交错排列）</para></param>
        /// <param name="sampleRate">Sample rate in Hz.<para>采样率（Hz）</para></param>
        /// <param name="channels">Channel count.<para>声道数</para></param>
        /// <returns>AudioClip.<para>音频数据</para></returns>
        public AudioClip BytesToAudioClip(byte[] data, int sampleRate, int channels)
        {
            if (sampleRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            if (channels <= 0)
                throw new ArgumentOutOfRangeException(nameof(channels));

            float[] clipData = new float[data.Length / 2];
            for (int i = 0; i < clipData.Length; i++)
                clipData[i] = byteFileToFloat(data[i * 2], data[i * 2 + 1]);

            // 裸 PCM 为交错排列，帧数 = 总样本数 / 声道数；不能整除说明数据损坏。
            // Raw PCM is interleaved: frames = total samples / channels; a remainder means corrupt data.
            int frames = clipData.Length / channels;
            if (frames <= 0 || frames * channels != clipData.Length)
                throw new ArgumentException("Raw 16-bit PCM sample count must be a positive multiple of channels.", nameof(data));

            AudioClip clip = AudioClip.Create("audioClip", frames, channels, sampleRate, false);
            clip.SetData(clipData, 0);
            return clip;
        }

        // 判断字节数据是否为 WAV 格式（RIFF/WAVE 头） / Checks whether byte data is WAV format (RIFF/WAVE header)
        private static bool IsWavData(byte[] data)
        {
            return data != null && data.Length >= 12 &&
                   Encoding.ASCII.GetString(data, 0, 4) == "RIFF" &&
                   Encoding.ASCII.GetString(data, 8, 4) == "WAVE";
        }

        /// <summary>
        ///  Float array to audio clip.
        ///  <para>单精度浮点型数组转音频文件</para>
        /// </summary>
        /// <param name="data">The float sample data.
        /// <para>浮点采样数据</para></param>
        /// <returns>AudioClip.</returns>
        /// <remarks>
        /// 旧签名按 16kHz 单声道处理；需要其它格式请调用带 sampleRate/channels 的重载。
        /// <para>The legacy signature assumes 16kHz mono; use the overload for other formats.</para>
        /// </remarks>
        public AudioClip FloatArrayToAudioClip(float[] data)
        {
            return FloatArrayToAudioClip(data, 16000, 1);
        }

        /// <summary>
        /// Float array to audio clip with explicit format.
        /// <para>单精度浮点型数组按指定采样率与声道转音频文件</para>
        /// </summary>
        /// <param name="data">Interleaved float samples.<para>交错的浮点采样数据</para></param>
        /// <param name="sampleRate">Sample rate in Hz.<para>采样率（Hz）</para></param>
        /// <param name="channels">Channel count.<para>声道数</para></param>
        /// <returns>AudioClip.</returns>
        public AudioClip FloatArrayToAudioClip(float[] data, int sampleRate, int channels)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));
            if (sampleRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            if (channels <= 0)
                throw new ArgumentOutOfRangeException(nameof(channels));

            // 与 BytesToAudioClip 一致：data 为交错采样，帧数 = 长度 / 声道数。
            // As with BytesToAudioClip: data is interleaved, frames = length / channels.
            int frames = data.Length / channels;
            if (frames <= 0 || frames * channels != data.Length)
                throw new ArgumentException("Float sample count must be a positive multiple of channels.", nameof(data));

            AudioClip clip = AudioClip.Create("audioClip", frames, channels, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // 两字节（小端）转归一化浮点采样 / Converts two bytes (little-endian) to a normalized float sample
        private float byteFileToFloat(byte first, byte second)
        {
            short sot;
            if (BitConverter.IsLittleEndian)
                sot = (short)(second << 8 | first);
            else
                sot = (short)(first << 8 | second);
            return sot / 32768.0f;
        }

        #region WAV

        // 强制保存为 16 位 .wav / Force-save as 16-bit .wav
        const int BlockSize_16Bit = 2;

        /// <summary>
        /// Load the audio clip with unity data path.
        /// <para>通过路径加载音频文件</para>
        /// </summary>
        /// <param name="filePath">The local file path. 
        /// <para>文件路径</para></param>
        /// <param name="name">the file name, please bring the suffix, eg: .wav
        /// <para>文件名字，请带着后缀,例如: .wav</para></param>
        public AudioClip GetAudioClipWithPath(string filePath, string name)
        {
            // C03-14：原实现只做 StartsWith 前缀判断，persistentDataPath + "/../任意目录" 可绕过；
            // 且 name 含 ../ 或为绝对路径时不受约束。改为 GetFullPath 规范化后比较：
            // 允许（a）目标落在 persistentDataPath / dataPath 之下，或（b）filePath 本身在许可根下且目标在 filePath 之下。
            // 规范化与读取同入 try：name 为 null / 路径含非法字符时与旧行为一致走 catch 返回 null，不向外抛
            try
            {
                string fullFilePath = Path.GetFullPath(filePath);
                string fullTarget = Path.GetFullPath(Path.Combine(filePath, name));
                string persistentRoot = Path.GetFullPath(Application.persistentDataPath);
                string dataRoot = Path.GetFullPath(Application.dataPath);

                bool targetUnderRoot =
                    fullTarget.StartsWith(persistentRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || fullTarget.StartsWith(dataRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || fullTarget == persistentRoot
                    || fullTarget == dataRoot;
                bool fileUnderRoot =
                    fullFilePath.StartsWith(persistentRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || fullFilePath.StartsWith(dataRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                bool targetUnderFile =
                    fullTarget.StartsWith(fullFilePath + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || fullTarget == fullFilePath;

                if (!(targetUnderRoot || (fileUnderRoot && targetUnderFile)))
                {
                    D.Warning(
                        "This only supports files that are stored using Unity's Application data path. \nTo load bundled resources use 'Resources.Load(\"filename\") typeof(AudioClip)' method. \nhttps://docs.unity3d.com/ScriptReference/Resources.Load.html");
                    return null;
                }

                byte[] fileBytes = File.ReadAllBytes(fullTarget);
                return ByteArrayToAudioClip(fileBytes, name);
            }
            catch (Exception e)
            {
                D.Error($"[ToolManager] Load audio '{name}' failed: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Get one audio clip with byte array
        /// <para>根据字节数据获取音频文件</para>
        /// </summary>
        /// <param name="fileBytes">Byte[] - A byte array
        /// <para>一个字节数组</para></param>
        /// <param name="name"> Audio clip name for byte array.
        /// <para>被创建音频的名字</para></param>
        /// <returns></returns>
        /// <exception cref="Exception">不支持位深度<para>Unsupported bit depth</para></exception>
        public AudioClip ByteArrayToAudioClip(byte[] fileBytes, string name)
        {
            // 最小 44 字节标准 WAV 头：不足时下面读偏移 16/20/24/34 会越界。
            // IsWavData 只校验前 12 字节的 RIFF/WAVE 标记，畸形/截断数据需在此拦住。
            if (fileBytes == null || fileBytes.Length < 44)
                throw new Exception($"Invalid wav data: at least 44 bytes required, got {fileBytes?.Length ?? 0}.");

            int subchunk1 = BitConverter.ToInt32(fileBytes, 16);
            ushort audioFormat = BitConverter.ToUInt16(fileBytes, 20);
            // NB: Only uncompressed PCM wav files are supported.
            string formatCode = FormatCode(audioFormat);
            // Debug.Assert* 在非 Development 构建被剥离：非法格式会静默产出错误 AudioClip
            if (audioFormat != 1 && audioFormat != 65534)
                throw new Exception(
                    $"Detected format code '{audioFormat}' {formatCode}, but only PCM and WaveFormatExtensable uncompressed formats are currently supported.");
            ushort channels = BitConverter.ToUInt16(fileBytes, 22);
            int sampleRate = BitConverter.ToInt32(fileBytes, 24);
            ushort bitDepth = BitConverter.ToUInt16(fileBytes, 34);
            // C03-10：subchunk1 直接来自文件字节，畸形数据会让 headerOffset 溢出 int 或越界，
            // BitConverter.ToInt32 在 ValidateWavDataSize 之前就崩 —— 用 long 计算并先校验头边界
            long headerOffsetLong = 16L + 4L + subchunk1 + 4L;
            if (headerOffsetLong < 0 || headerOffsetLong + 4 > fileBytes.Length)
                throw new Exception(
                    $"Invalid wav header: subchunk1 size {subchunk1} pushes the data header offset to {headerOffsetLong}, outside the {fileBytes.Length}-byte buffer.");
            int headerOffset = (int)headerOffsetLong;
            int subchunk2 = BitConverter.ToInt32(fileBytes, headerOffset);
            // C03-11：channels / sampleRate 非法值会让 AudioClip.Create 抛原生 ArgumentException，
            // 与本方法统一抛 Exception 的约定不符且报错误导 —— 提前校验给出明确信息
            if (channels < 1)
                throw new Exception($"Invalid wav header: channels {channels} must be at least 1.");
            if (sampleRate <= 0)
                throw new Exception($"Invalid wav header: sample rate {sampleRate} must be positive.");
            float[] data = bitDepth switch
            {
                8 => Convert8BitByteArrayToAudioClipData(fileBytes, headerOffset, subchunk2),
                16 => Convert16BitByteArrayToAudioClipData(fileBytes, headerOffset, subchunk2),
                24 => Convert24BitByteArrayToAudioClipData(fileBytes, headerOffset, subchunk2),
                32 => Convert32BitByteArrayToAudioClipData(fileBytes, headerOffset, subchunk2),
                _ => throw new Exception(bitDepth + " bit depth is not supported."),
            };
            AudioClip audioClip = AudioClip.Create(name, data.Length, channels, sampleRate, false);
            audioClip.SetData(data, 0);
            return audioClip;
        }

        #region wav file bytes to Unity AudioClip conversion methods wav文件字节到Unity AudioClip的转换方法

        /// <summary>
        /// 校验 WAV data 块长度字段，防止损坏文件在 Release 下因 Assert 失效而越界读取。
        /// <para>Validates the WAV data chunk size to prevent out-of-range reads when asserts are stripped in Release builds.</para>
        /// </summary>
        /// <param name="source">WAV 字节数据<para>WAV byte data</para></param>
        /// <param name="headerOffset">data 长度字段的起始偏移<para>Offset of the data size field</para></param>
        /// <param name="dataSize">外层解析出的 data 长度<para>Data size parsed from the outer header</para></param>
        /// <param name="bitDepth">位深度，仅用于错误信息<para>Bit depth, used in error messages only</para></param>
        /// <returns>校验后的 data 长度<para>Validated data size</para></returns>
        /// <exception cref="Exception">长度字段或数据区越界<para>Size field or data region is out of range</para></exception>
        private static int ValidateWavDataSize(byte[] source, int headerOffset, int dataSize, int bitDepth)
        {
            // 读取长度字段前先确认头未被截断；用 long 避免接近 int.MaxValue 时回绕。
            // Ensure the size field itself is present; use long to avoid integer overflow.
            if (source == null || headerOffset < 0 || (long)headerOffset + sizeof(int) > source.Length)
                throw new Exception($"Invalid {bitDepth}-bit wav header: data size field at {headerOffset} is out of range.");

            int wavSize = BitConverter.ToInt32(source, headerOffset);
            // 防御损坏文件：头声明的长度不得超过剩余字节数，否则 Assert 在 Release 下是 no-op 会越界。
            // 用 long 相加避免损坏文件把 wavSize 设为接近 int.MaxValue 时回绕成负数绕过检查。
            long required = (long)headerOffset + sizeof(int) + wavSize;
            int bytesPerSample = bitDepth / 8;
            // 注意：wavSize 与 dataSize 读的是同一偏移的同一字段，不能拿它们互相比对（恒真式）。
            // 真正的额外校验是长度能被位深整除，否则样本数不是整数。
            if (wavSize <= 0 || bytesPerSample <= 0 || wavSize % bytesPerSample != 0 || required > source.Length)
                throw new Exception($"Invalid {bitDepth}-bit wav data size: declared {wavSize}, available {source.Length - headerOffset - sizeof(int)}.");

            return wavSize;
        }

        // 8 位 WAV 数据转归一化浮点样本 / Converts 8-bit WAV data to normalized float samples
        private float[] Convert8BitByteArrayToAudioClipData(byte[] source, int headerOffset, int dataSize)
        {
            int wavSize = ValidateWavDataSize(source, headerOffset, dataSize, 8);
            headerOffset += sizeof(int);
            if (wavSize <= 0 || wavSize != dataSize)
                D.Error($"Failed to get valid 8-bit wav size: {wavSize} from data bytes: {dataSize} at offset: {headerOffset}");

            float[] data = new float[wavSize];
            // 8 位 PCM 是无符号 0~255，静音点为 128；须先减 128 再归一化到 -1~1。
            // 原实现用 sbyte.MaxValue 且未减 128，输出 0~2.0 并带直流偏置。
            // The old version used sbyte.MaxValue without subtracting 128, producing 0~2.0 with a DC offset
            const float midPoint = 128f;
            const float scale = 128f;
            int idx = 0;
            while (idx < wavSize)
            {
                data[idx] = (source[idx + headerOffset] - midPoint) / scale;
                ++idx;
            }

            return data;
        }

        // 16 位 WAV 数据转归一化浮点样本 / Converts 16-bit WAV data to normalized float samples
        private float[] Convert16BitByteArrayToAudioClipData(byte[] source, int headerOffset, int dataSize)
        {
            int wavSize = ValidateWavDataSize(source, headerOffset, dataSize, 16);
            headerOffset += sizeof(int);
            if (wavSize <= 0 || wavSize != dataSize)
                D.Error($"Failed to get valid 16-bit wav size: {wavSize} from data bytes: {dataSize} at offset: {headerOffset}");
            int x = sizeof(Int16); // block size = 2
            int convertedSize = wavSize / x;
            float[] data = new float[convertedSize];
            Int16 maxValue = Int16.MaxValue;
            int offset = 0;
            int idx = 0;
            while (idx < convertedSize)
            {
                offset = idx * x + headerOffset;
                data[idx] = (float)BitConverter.ToInt16(source, offset) / maxValue;
                ++idx;
            }

            if (data.Length != convertedSize)
                D.Error($"AudioClip .wav data is wrong size: {data.Length} == {convertedSize}");
            return data;
        }

        // 24 位 WAV 数据转归一化浮点样本 / Converts 24-bit WAV data to normalized float samples
        private float[] Convert24BitByteArrayToAudioClipData(byte[] source, int headerOffset, int dataSize)
        {
            int wavSize = ValidateWavDataSize(source, headerOffset, dataSize, 24);
            headerOffset += sizeof(int);
            if (wavSize <= 0 || wavSize != dataSize)
                D.Error($"Failed to get valid 24-bit wav size: {wavSize} from data bytes: {dataSize} at offset: {headerOffset}");
            int x = 3; // block size = 3
            int convertedSize = wavSize / x;
            int maxValue = Int32.MaxValue;
            float[] data = new float[convertedSize];
            byte[]
                block = new byte[sizeof(int)]; // using a 4 byte block for copying 3 bytes, then copy bytes with 1 offset
            int offset = 0;
            int idx = 0;
            while (idx < convertedSize)
            {
                offset = idx * x + headerOffset;
                Buffer.BlockCopy(source, offset, block, 1, x);
                data[idx] = (float)BitConverter.ToInt32(block, 0) / maxValue;
                ++idx;
            }

            if (data.Length != convertedSize)
                D.Error($"AudioClip .wav data is wrong size: {data.Length} == {convertedSize}");
            return data;
        }

        // 32 位 WAV 数据转归一化浮点样本 / Converts 32-bit WAV data to normalized float samples
        private float[] Convert32BitByteArrayToAudioClipData(byte[] source, int headerOffset, int dataSize)
        {
            int wavSize = ValidateWavDataSize(source, headerOffset, dataSize, 32);
            headerOffset += sizeof(int);
            if (wavSize <= 0 || wavSize != dataSize)
                D.Error($"Failed to get valid 32-bit wav size: {wavSize} from data bytes: {dataSize} at offset: {headerOffset}");
            int x = sizeof(float); // block size = 4
            int convertedSize = wavSize / x;
            Int32 maxValue = Int32.MaxValue;
            float[] data = new float[convertedSize];
            int offset = 0;
            int idx = 0;
            while (idx < convertedSize)
            {
                offset = idx * x + headerOffset;
                data[idx] = (float)BitConverter.ToInt32(source, offset) / maxValue;
                ++idx;
            }

            if (data.Length != convertedSize)
                D.Error($"AudioClip .wav data is wrong size: {data.Length} == {convertedSize}");
            return data;
        }

        #endregion

        /// <summary>
        /// Make one audio clip convert to byte array.
        /// <para>使一个音频文件转换为字节数组</para>
        /// </summary>
        /// <param name="audioClip">音频文件</param>
        /// <returns>Byte array<para>字节数组</para></returns>
        public byte[] AudioClipToByteArray(AudioClip audioClip)
        {
            MemoryStream stream = new MemoryStream();
            const int headerSize = 44;
            // get bit depth
            ushort bitDepth = 16; //BitDepth (audioClip);
            // NB: Only supports 16 bit
            //Debug.AssertFormat (bitDepth == 16, "Only converting 16 bit is currently supported. The audio clip data is {0} bit.", bitDepth);
            // total file size = 44-byte header + samples * channels * block size
            // 原实现漏乘 channels，立体声导出的 RIFF 头只声明了实际数据的一半
            int fileSize = audioClip.samples * audioClip.channels * BlockSize_16Bit + headerSize;
            // chunk descriptor (riff)
            WriteFileHeader(ref stream, fileSize);
            // file header (fmt)
            WriteFileFormat(ref stream, audioClip.channels, audioClip.frequency, bitDepth);
            // data chunks (data)
            WriteFileData(ref stream, audioClip, bitDepth);
            byte[] bytes = stream.ToArray();
            // Validate total bytes
            //Debug.AssertFormat(bytes.Length == fileSize, "Unexpected AudioClip to wav format byte count: {0} == {1}", bytes.Length, fileSize);
            // Save file to persistant storage location
            stream.Dispose();
            return bytes;
        }

        #region write .wav file functions

        // 写入 WAV RIFF 头 / Writes the WAV RIFF header
        private int WriteFileHeader(ref MemoryStream stream, int fileSize)
        {
            int count = 0;
            int total = 12;
            // riff chunk id
            byte[] riff = Encoding.ASCII.GetBytes("RIFF");
            count += WriteBytesToMemoryStream(ref stream, riff, "ID");
            // riff chunk size
            int chunkSize = fileSize - 8; // total size - 8 for the other two fields in the header
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(chunkSize), "CHUNK_SIZE");
            byte[] wave = Encoding.ASCII.GetBytes("WAVE");
            count += WriteBytesToMemoryStream(ref stream, wave, "FORMAT");
            // Validate header
            if (count != total)
                D.Error($"Unexpected wav descriptor byte count: {count} == {total}");
            return count;
        }

        // 写入 WAV fmt 块 / Writes the WAV fmt chunk
        private int WriteFileFormat(ref MemoryStream stream, int channels, int sampleRate, ushort bitDepth)
        {
            int count = 0;
            int total = 24;
            byte[] id = Encoding.ASCII.GetBytes("fmt ");
            count += WriteBytesToMemoryStream(ref stream, id, "FMT_ID");
            int subchunk1Size = 16; // 24 - 8
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(subchunk1Size), "SUBCHUNK_SIZE");
            ushort audioFormat = 1;
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(audioFormat), "AUDIO_FORMAT");
            ushort numChannels = Convert.ToUInt16(channels);
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(numChannels), "CHANNELS");
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(sampleRate), "SAMPLE_RATE");
            int byteRate = sampleRate * channels * BytesPerSample(bitDepth);
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(byteRate), "BYTE_RATE");
            ushort blockAlign = Convert.ToUInt16(channels * BytesPerSample(bitDepth));
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(blockAlign), "BLOCK_ALIGN");
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(bitDepth), "BITS_PER_SAMPLE");
            // Validate format
            if (count != total)
                D.Error($"Unexpected wav fmt byte count: {count} == {total}");
            return count;
        }

        // 写入 WAV data 块 / Writes the WAV data chunk
        private int WriteFileData(ref MemoryStream stream, AudioClip audioClip, ushort bitDepth)
        {
            int count = 0;
            int total = 8;
            // Copy float[] data from AudioClip
            float[] data = new float[audioClip.samples * audioClip.channels];
            audioClip.GetData(data, 0);
            byte[] bytes = ConvertAudioClipDataToInt16ByteArray(data);
            byte[] id = Encoding.ASCII.GetBytes("data");
            count += WriteBytesToMemoryStream(ref stream, id, "DATA_ID");
            // data chunk 大小须与上面写入的字节数一致：samples * channels * block size
            int subchunk2Size = checked(audioClip.samples * audioClip.channels * BlockSize_16Bit);
            count += WriteBytesToMemoryStream(ref stream, BitConverter.GetBytes(subchunk2Size), "SAMPLES");
            // Validate header
            if (count != total)
                D.Error($"Unexpected wav data id byte count: {count} == {total}");
            // Write bytes to stream
            count += WriteBytesToMemoryStream(ref stream, bytes, "DATA");
            // Validate audio data
            //Debug.AssertFormat(bytes.Length == subchunk2Size, "Unexpected AudioClip to wav subchunk2 size: {0} == {1}", bytes.Length, subchunk2Size);
            return count;
        }

        // 浮点采样转 16 位 PCM 字节数组 / Converts float samples to a 16-bit PCM byte array
        private byte[] ConvertAudioClipDataToInt16ByteArray(float[] data)
        {
            // C03-06：Convert.ToInt16 是 checked 语义，采样值 > 1.0 时抛 OverflowException → 改为饱和截断
            // C03-07：原实现每采样一次 BitConverter.GetBytes + MemoryStream.Write（1 分钟 48kHz 立体声 = 576 万次小分配）
            // → 预分配目标数组后直接按小端写入，零额外分配
            byte[] bytes = new byte[data.Length * sizeof(short)];
            const float maxValue = short.MaxValue;
            for (int i = 0; i < data.Length; i++)
            {
                short sample = (short)Mathf.Clamp(data[i] * maxValue, short.MinValue, short.MaxValue);
                int offset = i * sizeof(short);
                bytes[offset] = (byte)(sample & 0xFF);
                bytes[offset + 1] = (byte)((sample >> 8) & 0xFF);
            }

            return bytes;
        }

        // 写字节到内存流并返回字节数 / Writes bytes to the memory stream and returns the count
        private int WriteBytesToMemoryStream(ref MemoryStream stream, byte[] bytes, string tag = "")
        {
            int count = bytes.Length;
            stream.Write(bytes, 0, count);
            //Debug.LogFormat ("WAV:{0} wrote {1} bytes.", tag, count);
            return count;
        }

        #endregion

        /// <summary>
        /// 本框架 WAV 导出固定使用 16 位 PCM。
        /// <para>Returns the 16-bit PCM depth used by this framework's WAV export.</para>
        /// </summary>
        /// <returns>固定返回 16<para>Always returns 16</para></returns>
        /// <param name="audioClip">音频文件（仅保留参数以兼容旧签名）<para>Audio clip (kept for API compatibility)</para></param>
        /// <remarks>
        /// Unity 的 AudioClip 内部以 32 位浮点存储采样，不保留导入时的位深度元数据；
        /// 原实现用 samples*channels*length/frequency 推算位深度，结果与位深度无关且恒断言失败。
        /// 本方法保留公开签名以兼容调用方，返回实际导出位深 16。
        /// <para>Unity stores samples as 32-bit floats and exposes no source bit-depth metadata;
        /// the former formula was meaningless. Kept for API compatibility, returns the actual export depth 16.</para>
        /// </remarks>
        public ushort BitDepth(AudioClip audioClip) => 16;

        // 每采样字节数 / Bytes per sample
        private int BytesPerSample(ushort bitDepth)
        {
            return bitDepth / 8;
        }

        // WAV 格式码转可读名称 / Converts a WAV format code to a readable name
        private string FormatCode(ushort code)
        {
            switch (code)
            {
                case 1:
                    return "PCM";
                case 2:
                    return "ADPCM";
                case 3:
                    return "IEEE";
                case 7:
                    return "μ-law";
                case 65534:
                    return "WaveFormatExtensable";
                default:
                    D.Warning("Unknown wav code format:" + code);
                    return "";
            }
        }

        #endregion

        #endregion

        #region Related to screen.屏幕相关

        /// <summary>
        /// Set screen orientation.   
        /// <para>设置屏幕朝向</para>
        /// </summary>
        /// <param name="orientation">target orientation.<para>目标朝向</para></param>
        /// <remarks>
        /// 原实现只设置自动旋转标志，锁定自动旋转的设备上朝向不会变化；现在同时直接设置 Screen.orientation。
        /// <para>The former implementation only set auto-rotation flags, so locked devices never changed orientation; Screen.orientation is now set directly.</para>
        /// </remarks>
        public void ChangeScreenOrientation(OrientationType orientation)
        {
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = false;
            Screen.autorotateToLandscapeRight = false;
            switch (orientation)
            {
                case OrientationType.Portrait:
                    Screen.orientation = ScreenOrientation.Portrait;
                    Screen.autorotateToPortrait = true;
                    break;
                case OrientationType.PortraitUpsideDown:
                    Screen.orientation = ScreenOrientation.PortraitUpsideDown;
                    Screen.autorotateToPortraitUpsideDown = true;
                    break;
                case OrientationType.LandscapeLeft:
                    Screen.orientation = ScreenOrientation.LandscapeLeft;
                    Screen.autorotateToLandscapeLeft = true;
                    break;
                case OrientationType.LandscapeRight:
                    Screen.orientation = ScreenOrientation.LandscapeRight;
                    Screen.autorotateToLandscapeRight = true;
                    break;
            }
        }

        /// <summary>
        /// Screen position to world point.
        /// <para>屏幕坐标转世界坐标</para>
        /// </summary>
        /// <param name="screenPoint">screen point.<para>屏幕坐标，一般为Input.mousePosition</para></param>
        /// <param name="camera"> The camera to use to lookover . <para>用来观察的相机.</para></param>
        /// <param name="planeZ">Position with z axial.<para>Z轴位置. </para></param>
        /// <returns></returns>
        public Vector3 ScreenPointToWorldPoint(Vector2 screenPoint, Camera camera, float planeZ)
        {
            Vector3 position = new Vector3(screenPoint.x, screenPoint.y, planeZ);
            Vector3 worldPoint = camera.ScreenToWorldPoint(position);
            return worldPoint;
        }

        /// <summary>
        /// Get the mouse position in screen. 
        /// <para>获取鼠标在屏幕的坐标位置</para>
        /// </summary>
        /// <param name="center">Start at the center of the screen.
        /// <para>以屏幕中央开始</para></param>
        /// <returns>Current mouse position. <para>当前鼠标位置</para></returns>
        public Vector2 GetMousePosInScreen(bool center = true)
        {
            if (center)
                return Input.mousePosition - ScreenHalf;

            return Input.mousePosition;
        }

        /// <summary>
        /// Get the position orientation with screen center.
        /// <para>获取对于屏幕中心的位置方向</para>
        /// </summary>
        /// <param name="v2">Current position. 
        /// <para>当前坐标</para></param>
        /// <returns>Position orientation. 
        /// <para>位置方向</para></returns>
        public PositionOrientationType GetOrientationWithScreenCenter(Vector2 v2)
        {
            var half = ScreenHalf;
            if (v2.x > half.x || v2.x < -half.x || v2.y > half.y || v2.y < -half.y)
                return PositionOrientationType.None;
            if (v2 == Vector2.zero)
                return PositionOrientationType.Center;

            if (v2.x >= 0.0f && v2.y >= 0.0f)
                return PositionOrientationType.UpperRight;
            if (v2.x >= 0.0f && v2.y < 0.0f)
                return PositionOrientationType.LowRight;
            if (v2.x < 0.0f && v2.y >= 0.0f)
                return PositionOrientationType.UpperLeft;
            if (v2.x < 0.0f && v2.y < 0.0f)
                return PositionOrientationType.LeftLower;

            return PositionOrientationType.None;
        }

        #endregion


        /// <summary>
        /// Determine whether to re-enter the sector area.
        /// <para>判断是否在扇形范围</para>
        /// </summary>
        /// <param name="observer">观察者</param>
        /// <param name="target">被观察目标</param>
        /// <param name="angle">扇形角度</param>
        /// <param name="radius">扇形半径</param>
        /// <returns>bool</returns>
        public bool InTheSector(Transform observer, Transform target, float angle, float radius)
        {
            Vector3 dis = target.position - observer.position;

            // C03-08：点积因浮点误差可能略超 ±1，Acos 会返回 NaN 且 NaN < x 恒 false ——
            // 目标正好在正前方时扇形判定反而失效，必须先 clamp
            float dot = Mathf.Clamp(Vector3.Dot(dis.normalized, observer.forward), -1f, 1f);
            float angleAcos = Mathf.Acos(dot) * Mathf.Rad2Deg;

            if (angleAcos < angle * 0.5f && dis.magnitude < radius)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Uesr the camera shot a textrue2d.
        /// <para>通过摄像机截取一张图片</para>
        /// </summary>
        /// <param name="camera">截图片的相机</param>
        /// <param name="width">宽</param>
        /// <param name="height">长</param>
        /// <returns>Texture2D</returns>
        public Texture2D Screenshots(Camera camera, int width, int height)
        {
            // 保存原有状态：截图结束后必须恢复，否则该相机后续渲染会持续指向临时 RT，且泄漏 GPU 资源
            RenderTexture prevTarget = camera.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            RenderTexture rt = new RenderTexture(width, height, 16);
            // C03-13：tex2D 声明在 try 外；ReadPixels/Apply 抛异常时在 catch 中销毁，避免泄漏一张 GPU 纹理
            Texture2D tex2D = null;
            try
            {
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                tex2D = new Texture2D(width, height);
                tex2D.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex2D.Apply();
                return tex2D;
            }
            catch
            {
                // 异常路径：纹理已创建但不会返回给调用方，销毁防止 GPU 泄漏
                if (tex2D != null)
                    Object.Destroy(tex2D);
                throw;
            }
            finally
            {
                camera.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                Object.Destroy(rt);
            }
        }
    }

    /// <summary>
    /// The screen orientation type.
    /// <para>屏幕方向类型</para>
    /// </summary>
    public enum OrientationType
    {
        /// <summary>
        /// 竖屏
        /// <para>Portrait</para>
        /// </summary>
        Portrait = 0,

        /// <summary>
        /// 竖屏反转
        /// <para>Portrait upside down</para>
        /// </summary>
        PortraitUpsideDown,

        /// <summary>
        /// 左横屏
        /// <para>Landscape left</para>
        /// </summary>
        LandscapeLeft,

        /// <summary>
        /// 右横屏
        /// <para>Landscape right</para>
        /// </summary>
        LandscapeRight,
    }

    /// <summary>
    /// Position type.
    /// <para>位置类型</para>
    /// </summary>
    public enum PositionOrientationType
    {
        /// <summary>
        /// 非屏幕坐标
        /// <para>Not a screen coordinate</para>
        /// </summary>
        None,

        /// <summary>
        /// 中心
        /// <para>Center</para>
        /// </summary>
        Center,

        /// <summary>
        /// 左上
        /// <para>Upper left</para>
        /// </summary>
        UpperLeft,

        /// <summary>
        /// 右上
        /// <para>Upper right</para>
        /// </summary>
        UpperRight,

        /// <summary>
        /// 右下
        /// <para>Lower right</para>
        /// </summary>
        LowRight,

        /// <summary>
        /// 左下
        /// <para>Lower left</para>
        /// </summary>
        LeftLower,
    }
}