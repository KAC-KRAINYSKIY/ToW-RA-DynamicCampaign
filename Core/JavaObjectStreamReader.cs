using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ToWDynamicCampaign
{
    public sealed class JavaFieldDesc
    {
        public char TypeCode;
        public string Name;
        public string ClassName;
    }

    public sealed class JavaClassDesc
    {
        public string Name;
        public long SerialVersionUid;
        public byte Flags;
        public List<JavaFieldDesc> Fields = new List<JavaFieldDesc>();
        public List<object> ClassAnnotations = new List<object>();
        public JavaClassDesc SuperClass;
    }

    public sealed class JavaObject
    {
        public JavaClassDesc ClassDesc;
        public Dictionary<string, object> Fields = new Dictionary<string, object>(StringComparer.Ordinal);
        public List<object> Annotations = new List<object>();

        public string ClassName
        {
            get { return ClassDesc != null ? ClassDesc.Name : string.Empty; }
        }

        public object GetField(string name)
        {
            object v;
            return Fields.TryGetValue(name, out v) ? v : null;
        }

        public string GetStringField(string name)
        {
            object v = GetField(name);
            return v as string;
        }

        public int GetIntField(string name, int fallback)
        {
            object v = GetField(name);
            if (v is int) return (int)v;
            if (v is short) return (short)v;
            if (v is sbyte) return (sbyte)v;
            if (v is long) return (int)(long)v;
            return fallback;
        }

        public float GetFloatField(string name, float fallback)
        {
            object v = GetField(name);
            if (v is float) return (float)v;
            if (v is double) return (float)(double)v;
            return fallback;
        }

        public bool GetBoolField(string name, bool fallback)
        {
            object v = GetField(name);
            if (v is bool) return (bool)v;
            return fallback;
        }
    }

    public sealed class JavaEnum
    {
        public JavaClassDesc ClassDesc;
        public string ConstantName;
    }

    public sealed class JavaArray
    {
        public JavaClassDesc ClassDesc;
        public object[] Elements;
    }

    public sealed class JavaBlockData
    {
        public byte[] Data;
    }

    /// <summary>
    /// Pure C# read-only parser for Java Object Serialization Stream Protocol (0xACED 0x0005).
    /// Zero dependency on JDK/coreJ.bin and never executes Java class initializers.
    /// </summary>
    public sealed class JavaObjectStreamReader
    {
        private const byte TC_NULL = 0x70;
        private const byte TC_REFERENCE = 0x71;
        private const byte TC_CLASSDESC = 0x72;
        private const byte TC_OBJECT = 0x73;
        private const byte TC_STRING = 0x74;
        private const byte TC_ARRAY = 0x75;
        private const byte TC_CLASS = 0x76;
        private const byte TC_BLOCKDATA = 0x77;
        private const byte TC_ENDBLOCKDATA = 0x78;
        private const byte TC_RESET = 0x79;
        private const byte TC_BLOCKDATALONG = 0x7A;
        private const byte TC_EXCEPTION = 0x7B;
        private const byte TC_LONGSTRING = 0x7C;
        private const byte TC_PROXYCLASSDESC = 0x7D;
        private const byte TC_ENUM = 0x7E;

        private const byte SC_WRITE_METHOD = 0x01;
        private const byte SC_SERIALIZABLE = 0x02;
        private const byte SC_EXTERNALIZABLE = 0x04;
        private const byte SC_BLOCK_DATA = 0x08;
        private const int BaseWireHandle = 0x7E0000;

        private readonly byte[] _buf;
        private int _pos;
        private readonly List<object> _handles = new List<object>();

        private JavaObjectStreamReader(byte[] data)
        {
            _buf = data ?? new byte[0];
            _pos = 0;
        }

        public static List<object> ReadFile(string path)
        {
            return ReadBytes(File.ReadAllBytes(path));
        }

        public static List<object> ReadBytes(byte[] data)
        {
            JavaObjectStreamReader reader = new JavaObjectStreamReader(data);
            return reader.ReadStream();
        }

        private List<object> ReadStream()
        {
            if (_buf.Length < 4 || _buf[0] != 0xAC || _buf[1] != 0xED)
                throw new InvalidDataException("Not a Java Object Serialization stream.");
            _pos = 2;
            ushort version = ReadUInt16BE();
            if (version != 5)
                throw new InvalidDataException("Unsupported Java stream version: " + version);

            List<object> roots = new List<object>();
            while (_pos < _buf.Length)
            {
                roots.Add(ReadContent());
            }
            return roots;
        }

        private int NewHandle(object obj)
        {
            int idx = _handles.Count;
            _handles.Add(obj);
            return idx;
        }

        private object ReadContent()
        {
            byte tc = ReadByte();
            switch (tc)
            {
                case TC_OBJECT: return ReadObject();
                case TC_CLASS: return ReadClass();
                case TC_ARRAY: return ReadArray();
                case TC_STRING: return ReadString(false);
                case TC_LONGSTRING: return ReadString(true);
                case TC_ENUM: return ReadEnum();
                case TC_CLASSDESC: return ReadClassDescBody();
                case TC_PROXYCLASSDESC: return ReadProxyClassDescBody();
                case TC_REFERENCE: return ReadReference();
                case TC_NULL: return null;
                case TC_BLOCKDATA:
                    {
                        int len = ReadByte();
                        return new JavaBlockData { Data = ReadBytesRaw(len) };
                    }
                case TC_BLOCKDATALONG:
                    {
                        int len = ReadInt32BE();
                        return new JavaBlockData { Data = ReadBytesRaw(len) };
                    }
                case TC_RESET:
                    _handles.Clear();
                    return null;
                case TC_EXCEPTION:
                    _handles.Clear();
                    object ex = ReadContent();
                    _handles.Clear();
                    return ex;
                default:
                    throw new InvalidDataException(string.Format("Unexpected TC 0x{0:X2} at offset {1}", tc, _pos - 1));
            }
        }

        private object ReadReference()
        {
            int handle = ReadInt32BE();
            int idx = handle - BaseWireHandle;
            if (idx < 0 || idx >= _handles.Count)
                throw new InvalidDataException(string.Format("Invalid wire handle 0x{0:X8} at offset {1}", handle, _pos - 4));
            return _handles[idx];
        }

        private JavaClassDesc ReadClassDesc()
        {
            byte tc = ReadByte();
            switch (tc)
            {
                case TC_CLASSDESC: return ReadClassDescBody();
                case TC_PROXYCLASSDESC: return ReadProxyClassDescBody();
                case TC_NULL: return null;
                case TC_REFERENCE: return (JavaClassDesc)ReadReference();
                default:
                    throw new InvalidDataException(string.Format("Expected ClassDesc TC, got 0x{0:X2} at offset {1}", tc, _pos - 1));
            }
        }

        private JavaClassDesc ReadClassDescBody()
        {
            JavaClassDesc desc = new JavaClassDesc();
            desc.Name = ReadModifiedUtf8(ReadUInt16BE());
            desc.SerialVersionUid = ReadInt64BE();
            NewHandle(desc);
            desc.Flags = ReadByte();
            ushort fieldCount = ReadUInt16BE();
            for (int i = 0; i < fieldCount; i++)
            {
                JavaFieldDesc f = new JavaFieldDesc();
                f.TypeCode = (char)ReadByte();
                f.Name = ReadModifiedUtf8(ReadUInt16BE());
                if (f.TypeCode == '[' || f.TypeCode == 'L')
                {
                    f.ClassName = ReadContent() as string;
                }
                desc.Fields.Add(f);
            }
            desc.ClassAnnotations = ReadAnnotations();
            desc.SuperClass = ReadClassDesc();
            return desc;
        }

        private JavaClassDesc ReadProxyClassDescBody()
        {
            JavaClassDesc desc = new JavaClassDesc();
            desc.Name = "$Proxy";
            NewHandle(desc);
            int ifaceCount = ReadInt32BE();
            for (int i = 0; i < ifaceCount; i++)
            {
                ReadModifiedUtf8(ReadUInt16BE());
            }
            desc.ClassAnnotations = ReadAnnotations();
            desc.SuperClass = ReadClassDesc();
            return desc;
        }

        private object ReadClass()
        {
            JavaClassDesc desc = ReadClassDesc();
            NewHandle(desc);
            return desc;
        }

        private JavaEnum ReadEnum()
        {
            JavaClassDesc desc = ReadClassDesc();
            JavaEnum en = new JavaEnum { ClassDesc = desc };
            NewHandle(en);
            en.ConstantName = ReadContent() as string;
            return en;
        }

        private string ReadString(bool isLong)
        {
            long len = isLong ? ReadInt64BE() : ReadUInt16BE();
            string s = ReadModifiedUtf8((int)len);
            NewHandle(s);
            return s;
        }

        private JavaArray ReadArray()
        {
            JavaClassDesc desc = ReadClassDesc();
            JavaArray arr = new JavaArray { ClassDesc = desc };
            NewHandle(arr);
            int len = ReadInt32BE();
            arr.Elements = new object[len];
            char elemType = (desc != null && desc.Name != null && desc.Name.Length >= 2 && desc.Name[0] == '[')
                ? desc.Name[1]
                : 'L';
            for (int i = 0; i < len; i++)
            {
                arr.Elements[i] = ReadFieldValue(elemType);
            }
            return arr;
        }

        private JavaObject ReadObject()
        {
            JavaClassDesc desc = ReadClassDesc();
            JavaObject obj = new JavaObject { ClassDesc = desc };
            NewHandle(obj);

            List<JavaClassDesc> hierarchy = new List<JavaClassDesc>();
            for (JavaClassDesc c = desc; c != null; c = c.SuperClass)
            {
                hierarchy.Add(c);
            }
            hierarchy.Reverse();

            for (int i = 0; i < hierarchy.Count; i++)
            {
                JavaClassDesc cls = hierarchy[i];
                bool isExternalizable = (cls.Flags & SC_EXTERNALIZABLE) != 0;
                bool isSerializable = (cls.Flags & SC_SERIALIZABLE) != 0;

                if (isExternalizable)
                {
                    if ((cls.Flags & SC_BLOCK_DATA) != 0)
                    {
                        List<object> ann = ReadAnnotations();
                        obj.Annotations.AddRange(ann);
                    }
                    else
                    {
                        throw new NotSupportedException("Externalizable without SC_BLOCK_DATA is not supported: " + cls.Name);
                    }
                }
                else if (isSerializable)
                {
                    for (int f = 0; f < cls.Fields.Count; f++)
                    {
                        JavaFieldDesc fd = cls.Fields[f];
                        object val = ReadFieldValue(fd.TypeCode);
                        obj.Fields[fd.Name] = val;
                    }
                    if ((cls.Flags & SC_WRITE_METHOD) != 0)
                    {
                        List<object> ann = ReadAnnotations();
                        obj.Annotations.AddRange(ann);
                    }
                }
            }

            return obj;
        }

        private object ReadFieldValue(char typeCode)
        {
            switch (typeCode)
            {
                case 'B': return (sbyte)ReadByte();
                case 'C': return (char)ReadUInt16BE();
                case 'D': return ReadDoubleBE();
                case 'F': return ReadFloatBE();
                case 'I': return ReadInt32BE();
                case 'J': return ReadInt64BE();
                case 'S': return ReadInt16BE();
                case 'Z': return ReadByte() != 0;
                case '[':
                case 'L':
                    return ReadContent();
                default:
                    throw new InvalidDataException("Unknown Java field type code: " + typeCode);
            }
        }

        private List<object> ReadAnnotations()
        {
            List<object> list = new List<object>();
            while (true)
            {
                if (_pos >= _buf.Length)
                    throw new EndOfStreamException("Unexpected EOF while reading object annotations.");
                byte peek = _buf[_pos];
                if (peek == TC_ENDBLOCKDATA)
                {
                    _pos++;
                    break;
                }
                list.Add(ReadContent());
            }
            return list;
        }

        private byte ReadByte()
        {
            if (_pos >= _buf.Length) throw new EndOfStreamException();
            return _buf[_pos++];
        }

        private byte[] ReadBytesRaw(int count)
        {
            if (count < 0 || _pos + count > _buf.Length) throw new EndOfStreamException();
            byte[] res = new byte[count];
            Buffer.BlockCopy(_buf, _pos, res, 0, count);
            _pos += count;
            return res;
        }

        private ushort ReadUInt16BE()
        {
            if (_pos + 2 > _buf.Length) throw new EndOfStreamException();
            ushort v = (ushort)((_buf[_pos] << 8) | _buf[_pos + 1]);
            _pos += 2;
            return v;
        }

        private short ReadInt16BE()
        {
            return (short)ReadUInt16BE();
        }

        private int ReadInt32BE()
        {
            if (_pos + 4 > _buf.Length) throw new EndOfStreamException();
            int v = (_buf[_pos] << 24) | (_buf[_pos + 1] << 16) | (_buf[_pos + 2] << 8) | _buf[_pos + 3];
            _pos += 4;
            return v;
        }

        private long ReadInt64BE()
        {
            uint hi = (uint)ReadInt32BE();
            uint lo = (uint)ReadInt32BE();
            return (long)(((ulong)hi << 32) | lo);
        }

        private float ReadFloatBE()
        {
            byte[] b = ReadBytesRaw(4);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            return BitConverter.ToSingle(b, 0);
        }

        private double ReadDoubleBE()
        {
            byte[] b = ReadBytesRaw(8);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            return BitConverter.ToDouble(b, 0);
        }

        private string ReadModifiedUtf8(int byteLen)
        {
            if (byteLen == 0) return string.Empty;
            if (byteLen < 0 || _pos + byteLen > _buf.Length) throw new EndOfStreamException();
            int end = _pos + byteLen;
            StringBuilder sb = new StringBuilder(byteLen);
            int i = _pos;
            while (i < end)
            {
                int c = _buf[i] & 0xFF;
                if (c < 0x80)
                {
                    sb.Append((char)c);
                    i++;
                }
                else if ((c & 0xE0) == 0xC0 && i + 1 < end)
                {
                    int c2 = _buf[i + 1] & 0x3F;
                    sb.Append((char)(((c & 0x1F) << 6) | c2));
                    i += 2;
                }
                else if ((c & 0xF0) == 0xE0 && i + 2 < end)
                {
                    int c2 = _buf[i + 1] & 0x3F;
                    int c3 = _buf[i + 2] & 0x3F;
                    sb.Append((char)(((c & 0x0F) << 12) | (c2 << 6) | c3));
                    i += 3;
                }
                else
                {
                    sb.Append('?');
                    i++;
                }
            }
            _pos = end;
            return sb.ToString();
        }
    }
}
