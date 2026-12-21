//
//   PlistCS Property List (plist) serialization and parsing library.
//
//   https://github.com/animetrics/PlistCS
//
//   Copyright (c) 2011 Animetrics Inc. (marc@animetrics.com)
//
//   Permission is hereby granted, free of charge, to any person obtaining a copy
//   of this software and associated documentation files (the "Software"), to deal
//   in the Software without restriction, including without limitation the rights
//   to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
//   copies of the Software, and to permit persons to whom the Software is
//   furnished to do so, subject to the following conditions:
//
//   The above copyright notice and this permission notice shall be included in
//   all copies or substantial portions of the Software.
//
//   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
//   IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
//   FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
//   AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
//   LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
//   OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
//   THE SOFTWARE.


// Sabresaurus Note: parseBinaryReal has been modified from its state, please see the method's code for details

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace Sabresaurus.PlayerPrefsEditor
{
    public static class Plist
    {
        private static List<int> _offsetTable = new List<int>();
        private static List<byte> _objectTable = new List<byte>();
        private static int _refCount;
        private static int _objRefSize;
        private static int _offsetByteSize;
        private static long _offsetTableOffset;

        // 畸形/构造的 plist 会让 parse ↔ parseDictionary/parseArray、parseBinary ↔ parseBinaryDictionary/parseBinaryArray
        // 无限互递归，StackOverflowException 不可捕获且直接杀编辑器进程，因此统一限深
        private const int MaxParseDepth = 64;

        #region Public Functions

        public static object readPlist(string path)
        {
            using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                return readPlist(f, plistType.Auto);
            }
        }

        public static object readPlistSource(string source)
        {
            return readPlist(System.Text.Encoding.UTF8.GetBytes(source));
        }

        public static object readPlist(byte[] data)
        {
            return readPlist(new MemoryStream(data), plistType.Auto);
        }

        public static plistType getPlistType(Stream stream)
        {
            byte[] magicHeader = new byte[8];
            int bytesRead = stream.Read(magicHeader, 0, 8);

            // C04-217：按 ASCII 文本比较 "bplist00"。原实现用 BitConverter.ToInt64 与常量 3472403351741427810 比较，
            // 结果依赖平台字节序，大端机器上会把二进制 plist 误判成 XML；Read 的返回值也必须检查，短文件不足 8 字节
            return bytesRead == 8 && Encoding.ASCII.GetString(magicHeader) == "bplist00"
                ? plistType.Binary
                : plistType.Xml;
        }

        public static object readPlist(Stream stream, plistType type)
        {
            if (type == plistType.Auto)
            {
                type = getPlistType(stream);
                stream.Seek(0, SeekOrigin.Begin);
            }

            if (type == plistType.Binary)
            {
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    byte[] data = reader.ReadBytes((int)reader.BaseStream.Length);
                    return readBinary(data);
                }
            }
            else
            {
                XmlDocument xml = new XmlDocument();
                xml.XmlResolver = null;
                xml.Load(stream);
                return readXml(xml);
            }
        }

        public static void writeXml(object value, string path)
        {
            // 默认 StreamWriter 会写 UTF8 BOM，与内存版 UTF8-no-BOM 不一致；显式指定无 BOM 编码
            // (Default StreamWriter emits a BOM; use UTF8 without BOM to match the in-memory version)
            using (StreamWriter writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false)))
            {
                writer.Write(writeXml(value));
            }
        }

        public static void writeXml(object value, Stream stream)
        {
            // 同上，流版本也统一为 UTF8 无 BOM，避免头部多出 BOM 字节
            using (StreamWriter writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), 1024, true))
            {
                writer.Write(writeXml(value));
            }
        }

        public static string writeXml(object value)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                XmlWriterSettings xmlWriterSettings = new XmlWriterSettings();
                xmlWriterSettings.Encoding = new System.Text.UTF8Encoding(false);
                xmlWriterSettings.ConformanceLevel = ConformanceLevel.Document;
                xmlWriterSettings.Indent = true;

                using (XmlWriter xmlWriter = XmlWriter.Create(ms, xmlWriterSettings))
                {
                    xmlWriter.WriteStartDocument();
                    //xmlWriter.WriteComment("DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" " + "\"http://www.apple.com/DTDs/PropertyList-1.0.dtd\"");
                    // C04-218：Apple 实际 public ID 是 -//Apple//DTD PLIST 1.0//EN（原 -//Apple Computer// 写法不标准）
                    xmlWriter.WriteDocType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null);
                    xmlWriter.WriteStartElement("plist");
                    xmlWriter.WriteAttributeString("version", "1.0");
                    compose(value, xmlWriter);
                    xmlWriter.WriteEndElement();
                    xmlWriter.WriteEndDocument();
                    xmlWriter.Flush();
                    xmlWriter.Close();
                    return System.Text.Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }

        public static void writeBinary(object value, string path)
        {
            using (BinaryWriter writer = new BinaryWriter(new FileStream(path, FileMode.Create)))
            {
                writer.Write(writeBinary(value));
            }
        }

        public static void writeBinary(object value, Stream stream)
        {
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(writeBinary(value));
            }
        }

        public static byte[] writeBinary(object value)
        {
            _offsetTable.Clear();
            _objectTable.Clear();
            _refCount = 0;
            _objRefSize = 0;
            _offsetByteSize = 0;
            _offsetTableOffset = 0;

            //Do not count the root node, subtract by 1
            int totalRefs = countObject(value) - 1;

            _refCount = totalRefs;

            _objRefSize = RegulateNullBytes(BitConverter.GetBytes(_refCount)).Length;

            composeBinary(value);

            writeBinaryString("bplist00", false);

            _offsetTableOffset = (long)_objectTable.Count;

            _offsetTable.Add(_objectTable.Count - 8);

            _offsetByteSize = RegulateNullBytes(BitConverter.GetBytes(_offsetTable[_offsetTable.Count - 1])).Length;

            List<byte> offsetBytes = new List<byte>();

            _offsetTable.Reverse();

            for (int i = 0; i < _offsetTable.Count; i++)
            {
                _offsetTable[i] = _objectTable.Count - _offsetTable[i];
                byte[] buffer = RegulateNullBytes(BitConverter.GetBytes(_offsetTable[i]), _offsetByteSize);
                Array.Reverse(buffer);
                offsetBytes.AddRange(buffer);
            }

            _objectTable.AddRange(offsetBytes);

            _objectTable.AddRange(new byte[6]);
            _objectTable.Add(Convert.ToByte(_offsetByteSize));
            _objectTable.Add(Convert.ToByte(_objRefSize));

            var a = BitConverter.GetBytes((long)totalRefs + 1);
            Array.Reverse(a);
            _objectTable.AddRange(a);

            _objectTable.AddRange(BitConverter.GetBytes((long)0));
            a = BitConverter.GetBytes(_offsetTableOffset);
            Array.Reverse(a);
            _objectTable.AddRange(a);

            return _objectTable.ToArray();
        }

        #endregion

        #region Private Functions

        private static object readXml(XmlDocument xml)
        {
            XmlElement root = xml.DocumentElement;
            // 空文档 / 只有注释或声明的文档会让 DocumentElement 或 ChildNodes[0] 为 null
            if (root == null)
                throw new InvalidDataException("Plist XML document has no root element.");
            if (root.Name != "plist")
                throw new InvalidDataException($"Plist XML root element must be <plist>, but was <{root.Name}>.");

            // <plist> 下可能有注释/声明节点（XmlDocument 默认剔除空白，但注释会保留），取第一个元素节点
            foreach (XmlNode child in root.ChildNodes)
            {
                if (child.NodeType == XmlNodeType.Comment ||
                    child.NodeType == XmlNodeType.Whitespace ||
                    child.NodeType == XmlNodeType.SignificantWhitespace ||
                    child.NodeType == XmlNodeType.ProcessingInstruction ||
                    child.NodeType == XmlNodeType.XmlDeclaration)
                    continue;

                return parse(child, 0);
            }

            throw new InvalidDataException("Plist XML <plist> element has no content node.");
        }

        private static object readBinary(byte[] data)
        {
            _offsetTable.Clear();
            List<byte> offsetTableBytes = new List<byte>();
            _objectTable.Clear();
            _refCount = 0;
            _objRefSize = 0;
            _offsetByteSize = 0;
            _offsetTableOffset = 0;

            List<byte> bList = new List<byte>(data);

            // 损坏/截断的 plist 可能不足 32 字节 trailer，GetRange 会抛异常
            if (bList.Count < 32)
                throw new InvalidDataException("Binary plist is too short to contain a trailer.");

            List<byte> trailer = bList.GetRange(bList.Count - 32, 32);

            parseTrailer(trailer);

            // trailer 字段必须落在合法区间：字节宽度为 0 会让 parseOffsetTable 的 i += 0 永不推进，
            // offsetTableOffset 越界则 GetRange 抛 ArgumentException 而不是可读的错误
            if (_offsetByteSize < 1 || _offsetByteSize > 8 || _objRefSize < 1 || _objRefSize > 8)
                throw new InvalidDataException(
                    $"Binary plist trailer has an invalid byte size (offsetByteSize={_offsetByteSize}, objRefSize={_objRefSize}).");
            if (_offsetTableOffset < 0 || _offsetTableOffset > bList.Count - 32)
                throw new InvalidDataException(
                    $"Binary plist trailer offset {_offsetTableOffset} is outside the file (length={bList.Count}).");
            if (_refCount < 0)
                throw new InvalidDataException($"Binary plist trailer ref count {_refCount} is negative.");

            _objectTable = bList.GetRange(0, (int)_offsetTableOffset);

            offsetTableBytes = bList.GetRange((int)_offsetTableOffset, bList.Count - (int)_offsetTableOffset - 32);

            parseOffsetTable(offsetTableBytes);

            return parseBinary(0);
        }

        private static Dictionary<string, object> parseDictionary(XmlNode node, int depth)
        {
            XmlNodeList children = node.ChildNodes;
            if (children.Count % 2 != 0)
            {
                throw new DataMisalignedException("Dictionary elements must have an even number of child nodes");
            }

            Dictionary<string, object> dict = new Dictionary<string, object>();

            for (int i = 0; i < children.Count; i += 2)
            {
                XmlNode keynode = children[i];
                XmlNode valnode = children[i + 1];

                if (keynode.Name != "key")
                {
                    throw new ApplicationException("expected a key node");
                }

                object result = parse(valnode, depth);

                if (result != null)
                {
                    // 重复 key 用 Add 会抛 ArgumentException；覆盖式赋值与 compose 的"后写覆盖"行为一致
                    dict[keynode.InnerText] = result;
                }
            }

            return dict;
        }

        private static List<object> parseArray(XmlNode node, int depth)
        {
            List<object> array = new List<object>();

            foreach (XmlNode child in node.ChildNodes)
            {
                object result = parse(child, depth);
                if (result != null)
                {
                    array.Add(result);
                }
            }

            return array;
        }

        private static void composeArray(List<object> value, XmlWriter writer)
        {
            writer.WriteStartElement("array");
            foreach (object obj in value)
            {
                compose(obj, writer);
            }
            writer.WriteEndElement();
        }

        private static object parse(XmlNode node, int depth)
        {
            if (depth > MaxParseDepth)
                throw new InvalidDataException($"Plist nesting exceeds the maximum supported depth of {MaxParseDepth}.");

            switch (node.Name)
            {
                case "dict":
                    return parseDictionary(node, depth + 1);
                case "array":
                    return parseArray(node, depth + 1);
                case "string":
                    return node.InnerText;
                case "integer":
                    //  int result;
                    //int.TryParse(node.InnerText, System.Globalization.NumberFormatInfo.InvariantInfo, out result);
                    return Convert.ToInt32(node.InnerText, System.Globalization.NumberFormatInfo.InvariantInfo);
                case "real":
                    return Convert.ToDouble(node.InnerText, System.Globalization.NumberFormatInfo.InvariantInfo);
                case "false":
                    return false;
                case "true":
                    return true;
                case "null":
                    return null;
                case "date":
                    return XmlConvert.ToDateTime(node.InnerText, XmlDateTimeSerializationMode.Utc);
                case "data":
                    return Convert.FromBase64String(node.InnerText);
            }

            throw new ApplicationException(String.Format("Plist Node `{0}' is not supported", node.Name));
        }

        private static void compose(object value, XmlWriter writer)
        {

            // C04-219：原先把 null 写成 <string/>，读回（parse 的 "string" 分支取 InnerText）变成 ""，
            // null 语义在往返中丢失；与 composeBinary 一致直接拒绝 null
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value), "XML plist cannot encode a null value.");
            }

            if (value is string)
            {
                writer.WriteElementString("string", value as string);
            }
            else if (value is int || value is long)
            {
                // 分支接受 long，直接 (int)value 对装箱 long 是无效拆箱；用 IConvertible 走值转换并保留 long 范围
                writer.WriteElementString("integer",
                    Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)
                        .ToString(System.Globalization.NumberFormatInfo.InvariantInfo));
            }
            else if (value is System.Collections.Generic.Dictionary<string, object> ||
              value.GetType().ToString().StartsWith("System.Collections.Generic.Dictionary`2[System.String"))
            {
                //Convert to Dictionary<string, object>
                Dictionary<string, object> dic = value as Dictionary<string, object>;
                if (dic == null)
                {
                    dic = new Dictionary<string, object>();
                    IDictionary idic = (IDictionary)value;
                    foreach (var key in idic.Keys)
                    {
                        dic.Add(key.ToString(), idic[key]);
                    }
                }
                writeDictionaryValues(dic, writer);
            }
            else if (value is List<object>)
            {
                composeArray((List<object>)value, writer);
            }
            else if (value is byte[])
            {
                writer.WriteElementString("data", Convert.ToBase64String((Byte[])value));
            }
            else if (value is float || value is double)
            {
                // (double)value 对装箱 float 是无效拆箱，会抛 InvalidCastException；用 IConvertible 转换
                writer.WriteElementString("real",
                    Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)
                        .ToString(System.Globalization.NumberFormatInfo.InvariantInfo));
            }
            else if (value is DateTime)
            {
                DateTime time = (DateTime)value;
                string theString = XmlConvert.ToString(time, XmlDateTimeSerializationMode.Utc);
                writer.WriteElementString("date", theString);//, "yyyy-MM-ddTHH:mm:ssZ"));
            }
            else if (value is bool)
            {
                writer.WriteElementString(value.ToString().ToLower(), "");
            }
            else
            {
                throw new Exception(String.Format("Value type '{0}' is unhandled", value.GetType().ToString()));
            }
        }

        private static void writeDictionaryValues(Dictionary<string, object> dictionary, XmlWriter writer)
        {
            writer.WriteStartElement("dict");
            foreach (string key in dictionary.Keys)
            {
                object value = dictionary[key];
                writer.WriteElementString("key", key);
                compose(value, writer);
            }
            writer.WriteEndElement();
        }

        private static int countObject(object value)
        {
            int count = 0;
            switch (value.GetType().ToString())
            {
                case "System.Collections.Generic.Dictionary`2[System.String,System.Object]":
                    Dictionary<string, object> dict = (Dictionary<string, object>)value;
                    foreach (string key in dict.Keys)
                    {
                        count += countObject(dict[key]);
                    }
                    count += dict.Keys.Count;
                    count++;
                    break;
                case "System.Collections.Generic.List`1[System.Object]":
                    List<object> list = (List<object>)value;
                    foreach (object obj in list)
                    {
                        count += countObject(obj);
                    }
                    count++;
                    break;
                default:
                    count++;
                    break;
            }
            return count;
        }

        private static byte[] writeBinaryDictionary(Dictionary<string, object> dictionary)
        {
            List<byte> buffer = new List<byte>();
            List<byte> header = new List<byte>();
            List<int> refs = new List<int>();
            for (int i = dictionary.Count - 1; i >= 0; i--)
            {
                var o = new object[dictionary.Count];
                dictionary.Values.CopyTo(o, 0);
                composeBinary(o[i]);
                _offsetTable.Add(_objectTable.Count);
                refs.Add(_refCount);
                _refCount--;
            }
            for (int i = dictionary.Count - 1; i >= 0; i--)
            {
                var o = new string[dictionary.Count];
                dictionary.Keys.CopyTo(o, 0);
                composeBinary(o[i]);//);
                _offsetTable.Add(_objectTable.Count);
                refs.Add(_refCount);
                _refCount--;
            }

            if (dictionary.Count < 15)
            {
                header.Add(Convert.ToByte(0xD0 | Convert.ToByte(dictionary.Count)));
            }
            else
            {
                header.Add(0xD0 | 0xf);
                header.AddRange(writeBinaryInteger(dictionary.Count, false));
            }


            foreach (int val in refs)
            {
                byte[] refBuffer = RegulateNullBytes(BitConverter.GetBytes(val), _objRefSize);
                Array.Reverse(refBuffer);
                buffer.InsertRange(0, refBuffer);
            }

            buffer.InsertRange(0, header);


            _objectTable.InsertRange(0, buffer);

            return buffer.ToArray();
        }

        private static byte[] composeBinaryArray(List<object> objects)
        {
            List<byte> buffer = new List<byte>();
            List<byte> header = new List<byte>();
            List<int> refs = new List<int>();

            for (int i = objects.Count - 1; i >= 0; i--)
            {
                composeBinary(objects[i]);
                _offsetTable.Add(_objectTable.Count);
                refs.Add(_refCount);
                _refCount--;
            }

            if (objects.Count < 15)
            {
                header.Add(Convert.ToByte(0xA0 | Convert.ToByte(objects.Count)));
            }
            else
            {
                header.Add(0xA0 | 0xf);
                header.AddRange(writeBinaryInteger(objects.Count, false));
            }

            foreach (int val in refs)
            {
                byte[] refBuffer = RegulateNullBytes(BitConverter.GetBytes(val), _objRefSize);
                Array.Reverse(refBuffer);
                buffer.InsertRange(0, refBuffer);
            }

            buffer.InsertRange(0, header);

            _objectTable.InsertRange(0, buffer);

            return buffer.ToArray();
        }

        private static byte[] composeBinary(object obj)
        {
            // null 没有类型信息，原实现 obj.GetType() 直接 NRE；与 compose（抛异常）保持一致
            if (obj == null)
                throw new ArgumentNullException(nameof(obj), "Binary plist cannot encode a null value.");

            byte[] value;
            switch (obj.GetType().ToString())
            {
                case "System.Collections.Generic.Dictionary`2[System.String,System.Object]":
                    value = writeBinaryDictionary((Dictionary<string, object>)obj);
                    return value;

                case "System.Collections.Generic.List`1[System.Object]":
                    value = composeBinaryArray((List<object>)obj);
                    return value;

                case "System.Byte[]":
                    value = writeBinaryByteArray((byte[])obj);
                    return value;

                case "System.Double":
                    value = writeBinaryDouble((double)obj);
                    return value;

                case "System.Int32":
                    value = writeBinaryInteger((int)obj, true);
                    return value;

                case "System.String":
                    value = writeBinaryString((string)obj, true);
                    return value;

                case "System.DateTime":
                    value = writeBinaryDate((DateTime)obj);
                    return value;

                case "System.Boolean":
                    value = writeBinaryBool((bool)obj);
                    return value;

                default:
                    // 原实现返回空数组，会静默写出结构损坏的二进制 plist
                    throw new NotSupportedException($"Plist cannot encode the type `{obj.GetType()}' in binary form");
            }
        }

        public static byte[] writeBinaryDate(DateTime obj)
        {
            List<byte> buffer = new List<byte>(RegulateNullBytes(BitConverter.GetBytes(PlistDateConverter.ConvertToAppleTimeStamp(obj)), 8));
            buffer.Reverse();
            buffer.Insert(0, 0x33);
            _objectTable.InsertRange(0, buffer);
            return buffer.ToArray();
        }

        public static byte[] writeBinaryBool(bool obj)
        {
            List<byte> buffer = new List<byte>(new byte[1] { (bool)obj ? (byte)9 : (byte)8 });
            _objectTable.InsertRange(0, buffer);
            return buffer.ToArray();
        }

        private static byte[] writeBinaryInteger(int value, bool write)
        {
            List<byte> buffer = new List<byte>(BitConverter.GetBytes((long)value));
            buffer = new List<byte>(RegulateNullBytes(buffer.ToArray()));
            while (buffer.Count != Math.Pow(2, Math.Log(buffer.Count) / Math.Log(2)))
                buffer.Add(0);
            int header = 0x10 | (int)(Math.Log(buffer.Count) / Math.Log(2));

            buffer.Reverse();

            buffer.Insert(0, Convert.ToByte(header));

            if (write)
                _objectTable.InsertRange(0, buffer);

            return buffer.ToArray();
        }

        private static byte[] writeBinaryDouble(double value)
        {
            List<byte> buffer = new List<byte>(RegulateNullBytes(BitConverter.GetBytes(value), 4));
            while (buffer.Count != Math.Pow(2, Math.Log(buffer.Count) / Math.Log(2)))
                buffer.Add(0);
            int header = 0x20 | (int)(Math.Log(buffer.Count) / Math.Log(2));

            buffer.Reverse();

            buffer.Insert(0, Convert.ToByte(header));

            _objectTable.InsertRange(0, buffer);

            return buffer.ToArray();
        }

        private static byte[] writeBinaryByteArray(byte[] value)
        {
            List<byte> buffer = new List<byte>(value);
            List<byte> header = new List<byte>();
            if (value.Length < 15)
            {
                header.Add(Convert.ToByte(0x40 | Convert.ToByte(value.Length)));
            }
            else
            {
                header.Add(0x40 | 0xf);
                header.AddRange(writeBinaryInteger(buffer.Count, false));
            }

            buffer.InsertRange(0, header);

            _objectTable.InsertRange(0, buffer);

            return buffer.ToArray();
        }

        private static byte[] writeBinaryString(string value, bool head)
        {
            List<byte> buffer = new List<byte>();
            List<byte> header = new List<byte>();
            foreach (char chr in value.ToCharArray())
                buffer.Add(Convert.ToByte(chr));

            if (head)
            {
                if (value.Length < 15)
                {
                    header.Add(Convert.ToByte(0x50 | Convert.ToByte(value.Length)));
                }
                else
                {
                    header.Add(0x50 | 0xf);
                    header.AddRange(writeBinaryInteger(buffer.Count, false));
                }
            }

            buffer.InsertRange(0, header);

            _objectTable.InsertRange(0, buffer);

            return buffer.ToArray();
        }

        private static byte[] RegulateNullBytes(byte[] value)
        {
            return RegulateNullBytes(value, 1);
        }

        private static byte[] RegulateNullBytes(byte[] value, int minBytes)
        {
            // C04-222：不就地反转入参数组，调用方可能复用同一个数组
            byte[] reversed = (byte[])value.Clone();
            Array.Reverse(reversed);
            List<byte> bytes = new List<byte>(reversed);
            for (int i = 0; i < bytes.Count; i++)
            {
                if (bytes[i] == 0 && bytes.Count > minBytes)
                {
                    bytes.Remove(bytes[i]);
                    i--;
                }
                else
                    break;
            }

            if (bytes.Count < minBytes)
            {
                int dist = minBytes - bytes.Count;
                for (int i = 0; i < dist; i++)
                    bytes.Insert(0, 0);
            }

            value = bytes.ToArray();
            Array.Reverse(value);
            return value;
        }

        private static void parseTrailer(List<byte> trailer)
        {
            _offsetByteSize = BitConverter.ToInt32(RegulateNullBytes(trailer.GetRange(6, 1).ToArray(), 4), 0);
            _objRefSize = BitConverter.ToInt32(RegulateNullBytes(trailer.GetRange(7, 1).ToArray(), 4), 0);
            byte[] refCountBytes = trailer.GetRange(12, 4).ToArray();
            Array.Reverse(refCountBytes);
            _refCount = BitConverter.ToInt32(refCountBytes, 0);
            byte[] offsetTableOffsetBytes = trailer.GetRange(24, 8).ToArray();
            Array.Reverse(offsetTableOffsetBytes);
            _offsetTableOffset = BitConverter.ToInt64(offsetTableOffsetBytes, 0);
        }

        private static void parseOffsetTable(List<byte> offsetTableBytes)
        {
            int step = Math.Max(1, _offsetByteSize);
            for (int i = 0; i + _offsetByteSize <= offsetTableBytes.Count; i += step)
            {
                byte[] buffer = offsetTableBytes.GetRange(i, _offsetByteSize).ToArray();
                Array.Reverse(buffer);
                _offsetTable.Add(BitConverter.ToInt32(RegulateNullBytes(buffer, 4), 0));
            }
        }

        // 统一范围校验：畸形 plist 的 offset/ref 会指向对象表之外，List 的 GetRange 只会抛 ArgumentException，
        // 换成 InvalidDataException 让调用方（PlayerPrefsEditor）能识别为"文件损坏"
        private static byte GetObjectTableByte(int index)
        {
            if (index < 0 || index >= _objectTable.Count)
                throw new InvalidDataException($"Binary plist object table index {index} is out of range (count={_objectTable.Count}).");
            return _objectTable[index];
        }

        private static byte[] GetObjectTableRange(int start, int count)
        {
            if (start < 0 || count < 0 || start + count > _objectTable.Count)
                throw new InvalidDataException(
                    $"Binary plist object table range [{start}, {start + count}) is out of range (count={_objectTable.Count}).");
            return _objectTable.GetRange(start, count).ToArray();
        }

        private static int GetOffsetTableEntry(int objRef)
        {
            if (objRef < 0 || objRef >= _offsetTable.Count)
                throw new InvalidDataException($"Binary plist object ref {objRef} is out of range (count={_offsetTable.Count}).");
            return _offsetTable[objRef];
        }

        private static object parseBinaryDictionary(int objRef, int depth, HashSet<int> path)
        {
            Dictionary<string, object> buffer = new Dictionary<string, object>();
            List<int> refs = new List<int>();
            int refCount = 0;

            int objOffset = GetOffsetTableEntry(objRef);
            int refStartPosition;
            refCount = getCount(objOffset, out refStartPosition);


            if (refCount < 15)
                refStartPosition = objOffset + 1;
            else
                refStartPosition = objOffset + 2 + RegulateNullBytes(BitConverter.GetBytes(refCount), 1).Length;

            for (int i = refStartPosition; i < refStartPosition + refCount * 2 * _objRefSize; i += _objRefSize)
            {
                byte[] refBuffer = GetObjectTableRange(i, _objRefSize);
                Array.Reverse(refBuffer);
                refs.Add(BitConverter.ToInt32(RegulateNullBytes(refBuffer, 4), 0));
            }

            if (refs.Count < refCount * 2)
                throw new InvalidDataException(
                    $"Binary plist dictionary at ref {objRef} declares {refCount} entries but only {refs.Count} refs are readable.");

            for (int i = 0; i < refCount; i++)
            {
                buffer.Add((string)parseBinary(refs[i], depth + 1, path), parseBinary(refs[i + refCount], depth + 1, path));
            }

            return buffer;
        }

        private static object parseBinaryArray(int objRef, int depth, HashSet<int> path)
        {
            List<object> buffer = new List<object>();
            List<int> refs = new List<int>();
            int refCount = 0;

            int objOffset = GetOffsetTableEntry(objRef);
            int refStartPosition;
            refCount = getCount(objOffset, out refStartPosition);


            if (refCount < 15)
                refStartPosition = objOffset + 1;
            else
                //The following integer has a header aswell so we increase the refStartPosition by two to account for that.
                refStartPosition = objOffset + 2 + RegulateNullBytes(BitConverter.GetBytes(refCount), 1).Length;

            for (int i = refStartPosition; i < refStartPosition + refCount * _objRefSize; i += _objRefSize)
            {
                byte[] refBuffer = GetObjectTableRange(i, _objRefSize);
                Array.Reverse(refBuffer);
                refs.Add(BitConverter.ToInt32(RegulateNullBytes(refBuffer, 4), 0));
            }

            if (refs.Count < refCount)
                throw new InvalidDataException(
                    $"Binary plist array at ref {objRef} declares {refCount} entries but only {refs.Count} refs are readable.");

            for (int i = 0; i < refCount; i++)
            {
                buffer.Add(parseBinary(refs[i], depth + 1, path));
            }

            return buffer;
        }

        private static int getCount(int bytePosition, out int newBytePosition)
        {
            byte headerByte = GetObjectTableByte(bytePosition);
            byte headerByteTrail = Convert.ToByte(headerByte & 0xf);
            int count;
            if (headerByteTrail < 15)
            {
                count = headerByteTrail;
                newBytePosition = bytePosition + 1;
            }
            else
                count = (int)parseBinaryInt(bytePosition + 1, out newBytePosition);
            if (count < 0)
                throw new InvalidDataException($"Binary plist element count {count} is negative.");
            return count;
        }

        private static object parseBinary(int objRef)
        {
            return parseBinary(objRef, 0, new HashSet<int>());
        }

        private static object parseBinary(int objRef, int depth, HashSet<int> path)
        {
            if (depth > MaxParseDepth)
                throw new InvalidDataException($"Plist nesting exceeds the maximum supported depth of {MaxParseDepth}.");

            int objOffset = GetOffsetTableEntry(objRef);
            byte header = GetObjectTableByte(objOffset);

            // 自引用/环引用会让字典与数组互相无限递归：路径集合命中即拒绝
            if (!path.Add(objRef))
                throw new InvalidDataException($"Binary plist contains a cyclic object reference at ref {objRef}.");

            try
            {
                switch (header & 0xF0)
                {
                    case 0:
                        {
                            //If the byte is
                            //0 return null
                            //9 return true
                            //8 return false
                            return (header == 0) ? (object)null : ((header == 9) ? true : false);
                        }
                    case 0x10:
                        {
                            return parseBinaryInt(objOffset);
                        }
                    case 0x20:
                        {
                            return parseBinaryReal(objOffset);
                        }
                    case 0x30:
                        {
                            return parseBinaryDate(objOffset);
                        }
                    case 0x40:
                        {
                            return parseBinaryByteArray(objOffset);
                        }
                    case 0x50://String ASCII
                        {
                            return parseBinaryAsciiString(objOffset);
                        }
                    case 0x60://String Unicode
                        {
                            return parseBinaryUnicodeString(objOffset);
                        }
                    case 0xD0:
                        {
                            return parseBinaryDictionary(objRef, depth + 1, path);
                        }
                    case 0xA0:
                        {
                            return parseBinaryArray(objRef, depth + 1, path);
                        }
                }
                throw new Exception("This type is not supported");
            }
            finally
            {
                path.Remove(objRef);
            }
        }

        public static object parseBinaryDate(int headerPosition)
        {
            byte[] buffer = GetObjectTableRange(headerPosition + 1, 8);
            Array.Reverse(buffer);
            double appleTime = BitConverter.ToDouble(buffer, 0);
            DateTime result = PlistDateConverter.ConvertFromAppleTimeStamp(appleTime);
            return result;
        }

        private static object parseBinaryInt(int headerPosition)
        {
            int output;
            return parseBinaryInt(headerPosition, out output);
        }

        private static object parseBinaryInt(int headerPosition, out int newHeaderPosition)
        {
            byte header = GetObjectTableByte(headerPosition);
            int byteCount = (int)Math.Pow(2, header & 0xf);
            byte[] buffer = GetObjectTableRange(headerPosition + 1, byteCount);
            Array.Reverse(buffer);
            //Add one to account for the header byte
            newHeaderPosition = headerPosition + byteCount + 1;
            return BitConverter.ToInt32(RegulateNullBytes(buffer, 4), 0);
        }

        private static object parseBinaryReal(int headerPosition)
        {
            byte header = GetObjectTableByte(headerPosition);
            int byteCount = (int)Math.Pow(2, header & 0xf);
            byte[] buffer = GetObjectTableRange(headerPosition + 1, byteCount);
            Array.Reverse(buffer);

            // 原实现固定 ToSingle，8 字节 real(double) 会被误读：plist real 可以是 4 字节(float) 或 8 字节(double)，
            // 按实际字节数选择解析方式 (Fixed ToSingle misreads 8-byte reals; pick converter by byteCount)
            if (byteCount == 8)
                return BitConverter.ToDouble(buffer, 0);
            return BitConverter.ToSingle(buffer, 0);
        }

        private static object parseBinaryAsciiString(int headerPosition)
        {
            int charStartPosition;
            int charCount = getCount(headerPosition, out charStartPosition);

            var buffer = GetObjectTableRange(charStartPosition, charCount);
            return buffer.Length > 0 ? Encoding.ASCII.GetString(buffer) : string.Empty;
        }

        private static object parseBinaryUnicodeString(int headerPosition)
        {
            int charStartPosition;
            int charCount = getCount(headerPosition, out charStartPosition);
            charCount = charCount * 2;

            byte[] buffer = new byte[charCount];
            byte one, two;

            for (int i = 0; i < charCount; i += 2)
            {
                one = GetObjectTableByte(charStartPosition + i);
                two = GetObjectTableByte(charStartPosition + i + 1);

                if (BitConverter.IsLittleEndian)
                {
                    buffer[i] = two;
                    buffer[i + 1] = one;
                }
                else
                {
                    buffer[i] = one;
                    buffer[i + 1] = two;
                }
            }

            return Encoding.Unicode.GetString(buffer);
        }

        private static object parseBinaryByteArray(int headerPosition)
        {
            int byteStartPosition;
            int byteCount = getCount(headerPosition, out byteStartPosition);
            return GetObjectTableRange(byteStartPosition, byteCount);
        }

        #endregion
    }

    public enum plistType
    {
        Auto, Binary, Xml
    }

    public static class PlistDateConverter
    {
        // C04-221：原 public 可变静态字段，任何代码可全局改掉纪元偏移；改 private const
        private const long _timeDifference = 978307200;

        public static long GetAppleTime(long unixTime)
        {
            return unixTime - _timeDifference;
        }

        public static long GetUnixTime(long appleTime)
        {
            return appleTime + _timeDifference;
        }

        public static DateTime ConvertFromAppleTimeStamp(double timestamp)
        {
            DateTime origin = new DateTime(2001, 1, 1, 0, 0, 0, 0);
            return origin.AddSeconds(timestamp);
        }

        public static double ConvertToAppleTimeStamp(DateTime date)
        {
            DateTime begin = new DateTime(2001, 1, 1, 0, 0, 0, 0);
            TimeSpan diff = date - begin;
            return Math.Floor(diff.TotalSeconds);
        }
    }
}
