using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HS2MapEdit.Unbatch
{
    /// <summary>
    /// UnityFS バンドルの目次（ヘッダ・ブロック情報・中のファイル）を読み、LZ4 のバンドルなら自前で無圧縮にする。
    ///
    /// マップ MOD のデータブロックは **LZMA のもの（Tiny Room・Cafe）と LZ4HC のもの（Cyberpunk Interiors_01）がある。**
    /// （ヘッダの 0x43 は目次の圧縮形式で、中身とは別）
    ///   LZMA … C# の展開は遅い（Cafe 38MB にスタジオの Mono で 200 秒、2026-10-20 実測）。
    ///           Unity の AssetBundle.RecompressAssetBundleAsync に任せる（MapBundleSource）
    ///   LZ4  … ここで展開して無圧縮のバンドルを書く（UnpackLz4To）。Unity の再圧縮は本編で止まったことがある
    ///           （Cyberpunk Interiors_01、11 分たっても出力が無かった。2026-10-20）
    /// 無圧縮にしたあとは目次だけを読み、中のファイルはディスクの上の範囲（Slice）として AssetsTools.NET に渡す。
    /// </summary>
    internal static class FastBundle
    {
        internal class Node
        {
            public string name;
            public long offset, size;
            public uint flags;
            public bool IsSerializedFile { get { return (flags & 4) != 0; } }
        }

        internal class Info
        {
            public uint version;
            public string unityVersion, revision;
            public long totalSize;          // ヘッダに書かれたバンドル全体の大きさ
            public long dataStart;          // データブロックの先頭（バンドルの先頭から）
            public bool uncompressed;       // 全ブロックが無圧縮
            public bool hasLzma;            // LZMA のブロックがある（自前では展開できない）
            public List<uint[]> blocks = new List<uint[]>();   // 展開後の大きさ, 圧縮後の大きさ, flags
            public List<Node> nodes = new List<Node>();
        }

        /// <summary>バンドル全体の大きさ（ヘッダの値）だけを読む。zip から切り出すときに使う</summary>
        public static long ReadTotalSize(Stream s)
        {
            var r = new BinaryReader(s);
            if (ReadCString(r) != "UnityFS") throw new NotSupportedException("UnityFS ではない");
            BE32(r); ReadCString(r); ReadCString(r);
            return BE64(r);
        }

        public static Info Read(Stream s)
        {
            var info = new Info();
            long origin = s.Position;
            var r = new BinaryReader(s);
            string sig = ReadCString(r);
            if (sig != "UnityFS") throw new NotSupportedException("UnityFS ではない: " + sig);
            uint version = BE32(r);
            info.version = version;
            info.unityVersion = ReadCString(r);
            info.revision = ReadCString(r);
            info.totalSize = BE64(r);
            uint compBI = BE32(r), uncompBI = BE32(r), flags = BE32(r);
            if (version >= 7) Align16(s, origin);

            byte[] biRaw;
            if ((flags & 0x80) != 0)
            {
                long back = s.Position;
                s.Position = origin + info.totalSize - compBI;
                biRaw = r.ReadBytes((int)compBI);
                s.Position = back;
            }
            else
            {
                biRaw = r.ReadBytes((int)compBI);
            }
            int biType = (int)(flags & 0x3F);
            byte[] bi;
            if (biType == 0) bi = biRaw;
            else if (biType == 2 || biType == 3) { bi = new byte[uncompBI]; Lz4Decode(biRaw, 0, biRaw.Length, bi, 0, (int)uncompBI); }
            else throw new NotSupportedException("目次の圧縮形式 " + biType);
            if ((flags & 0x200) != 0) Align16(s, origin);
            info.dataStart = s.Position - origin;

            var br = new BinaryReader(new MemoryStream(bi));
            br.ReadBytes(16);   // hash
            int blockCount = (int)BE32(br);
            info.uncompressed = true;
            for (int i = 0; i < blockCount; i++)
            {
                uint u = BE32(br), c = BE32(br), f = BE16(br);
                info.blocks.Add(new[] { u, c, f });
                int type = (int)(f & 0x3F);
                if (type != 0) info.uncompressed = false;
                if (type == 1) info.hasLzma = true;
            }
            int nodeCount = (int)BE32(br);
            for (int i = 0; i < nodeCount; i++)
                info.nodes.Add(new Node { offset = BE64(br), size = BE64(br), flags = BE32(br), name = ReadCString(br) });
            return info;
        }

        /// <summary>
        /// src（先頭がバンドルの先頭）の LZ4 / 無圧縮のブロックを展開して、無圧縮の UnityFS バンドルとして dst に書く。
        /// ブロックの区切りと中のファイルの一覧は元のまま。LZMA のブロックがあれば NotSupportedException
        /// </summary>
        public static void UnpackLz4To(Stream src, Stream dst)
        {
            long origin = src.Position;
            Info info = Read(src);
            if (info.hasLzma) throw new NotSupportedException("LZMA のブロックがある");

            // 目次（無圧縮）
            var bi = new MemoryStream();
            var bw = new BinaryWriter(bi);
            bw.Write(new byte[16]);   // hash
            W32(bw, (uint)info.blocks.Count);
            foreach (uint[] b in info.blocks) { W32(bw, b[0]); W32(bw, b[0]); W16(bw, (ushort)(b[2] & ~0x3Fu)); }
            W32(bw, (uint)info.nodes.Count);
            foreach (Node n in info.nodes)
            {
                W64(bw, n.offset); W64(bw, n.size); W32(bw, n.flags);
                bw.Write(Encoding.UTF8.GetBytes(n.name)); bw.Write((byte)0);
            }
            byte[] biBytes = bi.ToArray();

            // ヘッダ（版は元のまま。7 以上なら 16 バイト境界に揃える）
            var head = new MemoryStream();
            var hw = new BinaryWriter(head);
            hw.Write(Encoding.ASCII.GetBytes("UnityFS")); hw.Write((byte)0);
            W32(hw, info.version);
            hw.Write(Encoding.UTF8.GetBytes(info.unityVersion)); hw.Write((byte)0);
            hw.Write(Encoding.UTF8.GetBytes(info.revision)); hw.Write((byte)0);
            long sizePos = head.Position;
            W64(hw, 0);   // 全体の大きさ（あとで埋める）
            W32(hw, (uint)biBytes.Length); W32(hw, (uint)biBytes.Length);
            W32(hw, 0x40);   // 目次はヘッダの直後・無圧縮
            if (info.version >= 7) while (head.Position % 16 != 0) hw.Write((byte)0);
            long dataSize = 0;
            foreach (uint[] b in info.blocks) dataSize += b[0];
            long total = head.Length + biBytes.Length + dataSize;
            head.Position = sizePos; W64(hw, total);

            dst.Write(head.ToArray(), 0, (int)head.Length);
            dst.Write(biBytes, 0, biBytes.Length);

            // データ
            src.Position = origin + info.dataStart;
            byte[] cbuf = new byte[0], ubuf = new byte[0];
            foreach (uint[] b in info.blocks)
            {
                int u = (int)b[0], c = (int)b[1], type = (int)(b[2] & 0x3F);
                if (cbuf.Length < c) cbuf = new byte[c];
                ReadFully(src, cbuf, c);
                if (type == 0) { dst.Write(cbuf, 0, c); continue; }
                if (type != 2 && type != 3) throw new NotSupportedException("ブロックの圧縮形式 " + type);
                if (ubuf.Length < u) ubuf = new byte[u];
                Lz4Decode(cbuf, 0, c, ubuf, 0, u);
                dst.Write(ubuf, 0, u);
            }
        }

        private static void ReadFully(Stream s, byte[] buf, int n)
        {
            for (int at = 0; at < n;)
            {
                int k = s.Read(buf, at, n - at);
                if (k <= 0) throw new EndOfStreamException();
                at += k;
            }
        }

        private static void W16(BinaryWriter w, ushort v) { w.Write((byte)(v >> 8)); w.Write((byte)v); }
        private static void W32(BinaryWriter w, uint v) { w.Write((byte)(v >> 24)); w.Write((byte)(v >> 16)); w.Write((byte)(v >> 8)); w.Write((byte)v); }
        private static void W64(BinaryWriter w, long v) { W32(w, (uint)(v >> 32)); W32(w, (uint)v); }

        /// <summary>LZ4 のブロック形式（フレームなし）の展開</summary>
        private static void Lz4Decode(byte[] src, int sp, int srcLen, byte[] dst, int dp, int dstLen)
        {
            int send = sp + srcLen, dend = dp + dstLen;
            while (sp < send)
            {
                int token = src[sp++];
                int lit = token >> 4;
                if (lit == 15) { int b; do { b = src[sp++]; lit += b; } while (b == 255); }
                Buffer.BlockCopy(src, sp, dst, dp, lit);
                sp += lit; dp += lit;
                if (sp >= send) break;   // 最後のシーケンスはリテラルだけ

                int offset = src[sp] | (src[sp + 1] << 8);
                sp += 2;
                int ml = token & 15;
                if (ml == 15) { int b; do { b = src[sp++]; ml += b; } while (b == 255); }
                ml += 4;
                int from = dp - offset;
                if (offset >= ml) { Buffer.BlockCopy(dst, from, dst, dp, ml); dp += ml; }
                else for (int i = 0; i < ml; i++) dst[dp++] = dst[from++];   // 重なるコピーは1バイトずつ
            }
            if (dp != dend) throw new InvalidDataException($"LZ4 の展開サイズが合わない（{dp} / {dend}）");
        }

        private static string ReadCString(BinaryReader r)
        {
            var b = new List<byte>();
            byte c;
            while ((c = r.ReadByte()) != 0) b.Add(c);
            return Encoding.UTF8.GetString(b.ToArray());
        }

        private static void Align16(Stream s, long origin)
        {
            long p = s.Position - origin;
            if (p % 16 != 0) s.Position += 16 - p % 16;
        }

        private static ushort BE16(BinaryReader r) { var b = r.ReadBytes(2); return (ushort)(b[0] << 8 | b[1]); }
        private static uint BE32(BinaryReader r) { var b = r.ReadBytes(4); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
        private static long BE64(BinaryReader r) { return (long)BE32(r) << 32 | BE32(r); }
    }

    /// <summary>
    /// 大きなストリームの一部を、先頭からのストリームとして見せる。
    /// 複数の Slice が同じ inner を共有するので、読むたびに自分の位置へ seek し直す
    /// </summary>
    internal class Slice : Stream
    {
        private readonly Stream inner;
        private readonly long start, length;
        private long pos;
        public Slice(Stream inner, long start, long length) { this.inner = inner; this.start = start; this.length = length; }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position { get { return pos; } set { pos = value; } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            long left = length - pos;
            if (left <= 0) return 0;
            if (count > left) count = (int)left;
            inner.Position = start + pos;
            int n = inner.Read(buffer, offset, count);
            pos += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            switch (origin)
            {
                case SeekOrigin.Begin: pos = offset; break;
                case SeekOrigin.Current: pos += offset; break;
                default: pos = length + offset; break;
            }
            return pos;
        }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }
}
