// 纯 C# 的 PSD 读取 + 图层组拍平（不依赖 UnityEngine，便于在编辑器外复用/校验）。
// 只支持 8bit RGB(A) 的普通 PSD（version 1）与 PSB（version 2）；图层效果/混合模式按「正常」处理，
// 菜单界面 PSD 的图层全部是正常混合、无蒙版、无剪贴，拍平结果与 PS 合成图一致。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HippoEditor.Psd
{
    public class PsdLayer
    {
        public string Name;
        public int Top, Left, Bottom, Right;
        public string BlendKey;
        public byte Opacity = 255;
        public byte FillOpacity = 255;
        public byte Clipping;
        public byte Flags;
        /// <summary>0 普通图层；1/2 组（展开/折叠）；3 组结束标记。</summary>
        public int SectionType;
        public byte[] R, G, B, A;
        public bool Hidden { get { return (Flags & 2) != 0; } }
        public bool IsGroup { get { return SectionType == 1 || SectionType == 2; } }
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
        internal List<short> ChannelIds = new List<short>();
        internal List<long> ChannelLens = new List<long>();
        internal int MaskTop, MaskLeft, MaskBottom, MaskRight;
    }

    /// <summary>图层树节点：Children 按 PS 图层面板顺序（上 → 下）。</summary>
    public class PsdNode
    {
        public PsdLayer Layer;
        public List<PsdNode> Children = new List<PsdNode>();
        public bool IsGroup { get { return Layer == null || Layer.IsGroup; } }
        public string Name { get { return Layer == null ? "<root>" : Layer.Name; } }
        public bool Hidden { get { return Layer != null && Layer.Hidden; } }
    }

    /// <summary>拍平后的位图（直通 alpha，行序自上而下），以及它在画布上的位置（PS 坐标，y 向下）。</summary>
    public class PsdBitmap
    {
        public int X, Y, Width, Height;
        public byte[] Rgba;
        /// <summary>去掉零星杂点后的实体范围（PS 坐标）。</summary>
        public int BodyX, BodyY, BodyWidth, BodyHeight;

        /// <summary>
        /// 轮廓：每 step 列取一次实体范围内最上/最下的不透明像素（相对本图顶边，-1 = 空列）。
        /// 用来算上方模块掉下来时压在谁身上、压多深（斜木牌不能只看包围盒）。
        /// </summary>
        public void ComputeProfiles(int step, out int[] top, out int[] bottom)
        {
            if (step < 1) step = 1;
            int cols = (Width + step - 1) / step;
            top = new int[cols];
            bottom = new int[cols];
            int y0 = BodyY - Y, y1 = BodyY - Y + BodyHeight - 1;
            int x0 = BodyX - X, x1 = BodyX - X + BodyWidth - 1;
            for (int c = 0; c < cols; c++)
            {
                top[c] = -1;
                bottom[c] = -1;
                int xa = c * step, xb = Math.Min(Width - 1, xa + step - 1);
                for (int x = Math.Max(xa, x0); x <= Math.Min(xb, x1); x++)
                {
                    for (int y = y0; y <= y1; y++)
                        if (Rgba[(y * Width + x) * 4 + 3] > 128) { if (top[c] < 0 || y < top[c]) top[c] = y; break; }
                    for (int y = y1; y >= y0; y--)
                        if (Rgba[(y * Width + x) * 4 + 3] > 128) { if (y > bottom[c]) bottom[c] = y; break; }
                }
            }
        }
    }

    public class PsdDocument
    {
        public int Width, Height, Channels, Depth, ColorMode, Version;
        public List<PsdLayer> Layers = new List<PsdLayer>();   // 文件顺序（下 → 上）

        private BinaryReader _br;
        private Stream _s;

        public static PsdDocument Load(string path)
        {
            var doc = new PsdDocument();
            doc._s = new MemoryStream(File.ReadAllBytes(path));
            doc._br = new BinaryReader(doc._s);
            doc.Read();
            doc._br = null;
            doc._s = null;
            return doc;
        }

        // ---------------- 读取 ----------------

        private int U16() { var b = _br.ReadBytes(2); return (b[0] << 8) | b[1]; }
        private short I16() { var b = _br.ReadBytes(2); return (short)((b[0] << 8) | b[1]); }
        private int I32() { var b = _br.ReadBytes(4); return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]; }
        private long U32() { return (uint)I32(); }
        private long I64() { long hi = U32(); long lo = U32(); return (hi << 32) | lo; }
        private long Len() { return Version == 2 ? I64() : U32(); }
        private string Sig() { return Encoding.ASCII.GetString(_br.ReadBytes(4)); }

        private void Read()
        {
            if (Sig() != "8BPS") throw new InvalidDataException("不是 PSD 文件");
            Version = U16();
            _br.ReadBytes(6);
            Channels = U16();
            Height = I32();
            Width = I32();
            Depth = U16();
            ColorMode = U16();
            if (Depth != 8) throw new NotSupportedException("只支持 8 位/通道的 PSD，当前 " + Depth);
            if (ColorMode != 3) throw new NotSupportedException("只支持 RGB 颜色模式的 PSD，当前模式 " + ColorMode);

            long colorModeLen = U32();
            _s.Position += colorModeLen;   // color mode data
            long resourcesLen = U32();
            _s.Position += resourcesLen;   // image resources
            long lmLen = Len();
            long lmEnd = _s.Position + lmLen;
            if (lmLen > 0)
            {
                long liLen = Len();
                long liEnd = _s.Position + liLen;
                if (liLen > 0) ReadLayers();
                _s.Position = liEnd;
            }
            _s.Position = lmEnd;
        }

        private static readonly HashSet<string> LongKeys = new HashSet<string>
        {
            "LMsk", "Lr16", "Lr32", "Layr", "Mt16", "Mt32", "Mtrn", "Alph", "FMsk", "lnk2", "FEid", "FXid", "PxSD"
        };

        private void ReadLayers()
        {
            int count = Math.Abs((int)I16());
            for (int i = 0; i < count; i++)
            {
                var L = new PsdLayer();
                L.Top = I32(); L.Left = I32(); L.Bottom = I32(); L.Right = I32();
                int nch = U16();
                for (int c = 0; c < nch; c++) { L.ChannelIds.Add(I16()); L.ChannelLens.Add(Len()); }
                Sig();
                L.BlendKey = Sig();
                L.Opacity = _br.ReadByte();
                L.Clipping = _br.ReadByte();
                L.Flags = _br.ReadByte();
                _br.ReadByte();
                long extraLen = U32();
                long extraEnd = _s.Position + extraLen;

                long maskLen = U32();
                long maskEnd = _s.Position + maskLen;
                if (maskLen >= 16) { L.MaskTop = I32(); L.MaskLeft = I32(); L.MaskBottom = I32(); L.MaskRight = I32(); }
                _s.Position = maskEnd;
                long blendRangesLen = U32();
                _s.Position += blendRangesLen;   // blending ranges

                int nameLen = _br.ReadByte();
                var nameBytes = _br.ReadBytes(nameLen);
                int padded = ((nameLen + 1 + 3) / 4) * 4;
                _s.Position += padded - (nameLen + 1);
                L.Name = Encoding.Default.GetString(nameBytes);

                while (_s.Position < extraEnd - 12)
                {
                    string sig = Sig();
                    if (sig != "8BIM" && sig != "8B64") break;
                    string key = Sig();
                    long len = (Version == 2 && LongKeys.Contains(key)) ? I64() : U32();
                    long dataEnd = _s.Position + len;
                    if (key == "luni")
                    {
                        int n = I32();
                        var sb = new StringBuilder();
                        for (int k = 0; k < n; k++) sb.Append((char)U16());
                        L.Name = sb.ToString().TrimEnd('\0');
                    }
                    else if (key == "lsct" || key == "lsdk")
                    {
                        L.SectionType = I32();
                    }
                    else if (key == "iOpa")
                    {
                        L.FillOpacity = _br.ReadByte();
                    }
                    _s.Position = dataEnd;
                }
                _s.Position = extraEnd;
                Layers.Add(L);
            }

            foreach (var L in Layers)
            {
                for (int c = 0; c < L.ChannelIds.Count; c++)
                {
                    long start = _s.Position;
                    long clen = L.ChannelLens[c];
                    short id = L.ChannelIds[c];
                    int w = L.Width, h = L.Height;
                    if (id == -2 || id == -3) { w = L.MaskRight - L.MaskLeft; h = L.MaskBottom - L.MaskTop; }
                    byte[] plane = null;
                    if (clen >= 2 && w > 0 && h > 0) plane = ReadPlane(w, h, clen);
                    _s.Position = start + clen;
                    if (id == 0) L.R = plane;
                    else if (id == 1) L.G = plane;
                    else if (id == 2) L.B = plane;
                    else if (id == -1) L.A = plane;
                }
            }
        }

        private byte[] ReadPlane(int w, int h, long clen)
        {
            int comp = U16();
            var plane = new byte[w * h];
            if (comp == 0)
            {
                var d = _br.ReadBytes(w * h);
                Array.Copy(d, plane, d.Length);
            }
            else if (comp == 1)
            {
                var counts = new int[h];
                for (int y = 0; y < h; y++) counts[y] = Version == 2 ? I32() : U16();
                for (int y = 0; y < h; y++) UnpackBits(_br.ReadBytes(counts[y]), plane, y * w, w);
            }
            else
            {
                var raw = Inflate(_br.ReadBytes((int)clen - 2), w * h);
                if (comp == 3)
                {
                    for (int y = 0; y < h; y++)
                        for (int x = 1; x < w; x++)
                            raw[y * w + x] = (byte)(raw[y * w + x] + raw[y * w + x - 1]);
                }
                Array.Copy(raw, plane, Math.Min(raw.Length, plane.Length));
            }
            return plane;
        }

        private static byte[] Inflate(byte[] d, int size)
        {
            var outb = new byte[size];
            using (var ms = new MemoryStream(d, 2, d.Length - 2))
            using (var ds = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Decompress))
            {
                int read = 0, n;
                while (read < size && (n = ds.Read(outb, read, size - read)) > 0) read += n;
            }
            return outb;
        }

        private static void UnpackBits(byte[] src, byte[] dst, int off, int count)
        {
            int i = 0, o = 0;
            while (i < src.Length && o < count)
            {
                int n = (sbyte)src[i++];
                if (n >= 0)
                {
                    for (int k = 0; k <= n && i < src.Length && o < count; k++) dst[off + o++] = src[i++];
                }
                else if (n != -128 && i < src.Length)
                {
                    byte v = src[i++];
                    for (int k = 0; k < 1 - n && o < count; k++) dst[off + o++] = v;
                }
            }
        }

        // ---------------- 图层树 ----------------

        public PsdNode BuildTree()
        {
            var root = new PsdNode();
            var stack = new Stack<PsdNode>();
            stack.Push(root);
            for (int i = Layers.Count - 1; i >= 0; i--)
            {
                var L = Layers[i];
                if (L.SectionType == 3)
                {
                    if (stack.Count > 1) stack.Pop();
                    continue;
                }
                var n = new PsdNode { Layer = L };
                stack.Peek().Children.Add(n);
                if (L.IsGroup) stack.Push(n);
            }
            return root;
        }

        // ---------------- 拍平 ----------------

        /// <summary>把节点（组或单图层）按正常混合拍平，裁掉透明边；全透明返回 null。</summary>
        public PsdBitmap Flatten(PsdNode node)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            UnionRect(node, ref minX, ref minY, ref maxX, ref maxY);
            if (minX >= maxX || minY >= maxY) return null;
            int bw = maxX - minX, bh = maxY - minY;
            var buf = new float[bw * bh * 4];   // 预乘
            if (node.IsGroup) Blend(node, buf, minX, minY, bw, bh);
            else BlendLayer(node.Layer, buf, minX, minY, bw, bh);

            int tx0 = bw, ty0 = bh, tx1 = -1, ty1 = -1;
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                    if (buf[(y * bw + x) * 4 + 3] > 0.004f)
                    {
                        if (x < tx0) tx0 = x;
                        if (y < ty0) ty0 = y;
                        if (x > tx1) tx1 = x;
                        if (y > ty1) ty1 = y;
                    }
            if (tx1 < 0) return null;

            int ow = tx1 - tx0 + 1, oh = ty1 - ty0 + 1;
            var bmp = new PsdBitmap { X = minX + tx0, Y = minY + ty0, Width = ow, Height = oh, Rgba = new byte[ow * oh * 4] };
            for (int y = 0; y < oh; y++)
            {
                for (int x = 0; x < ow; x++)
                {
                    int si = ((y + ty0) * bw + (x + tx0)) * 4;
                    int di = (y * ow + x) * 4;
                    float a = buf[si + 3];
                    if (a > 0.0001f)
                    {
                        bmp.Rgba[di] = ToByte(buf[si] / a);
                        bmp.Rgba[di + 1] = ToByte(buf[si + 1] / a);
                        bmp.Rgba[di + 2] = ToByte(buf[si + 2] / a);
                    }
                    bmp.Rgba[di + 3] = ToByte(a);
                }
            }
            ComputeBody(bmp);
            return bmp;
        }

        /// <summary>实体范围：至少有 minRun 个不透明像素的行/列才算，过滤掉零星杂点。</summary>
        private static void ComputeBody(PsdBitmap bmp)
        {
            const int minRun = 6;
            int w = bmp.Width, h = bmp.Height;
            var rows = new int[h];
            var cols = new int[w];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (bmp.Rgba[(y * w + x) * 4 + 3] > 128) { rows[y]++; cols[x]++; }
            int y0 = 0, y1 = h - 1, x0 = 0, x1 = w - 1;
            while (y0 < h - 1 && rows[y0] < minRun) y0++;
            while (y1 > y0 && rows[y1] < minRun) y1--;
            while (x0 < w - 1 && cols[x0] < minRun) x0++;
            while (x1 > x0 && cols[x1] < minRun) x1--;
            bmp.BodyX = bmp.X + x0;
            bmp.BodyY = bmp.Y + y0;
            bmp.BodyWidth = x1 - x0 + 1;
            bmp.BodyHeight = y1 - y0 + 1;
        }

        private static byte ToByte(float v)
        {
            int x = (int)Math.Round(v * 255f);
            return (byte)(x < 0 ? 0 : x > 255 ? 255 : x);
        }

        private static void UnionRect(PsdNode n, ref int minX, ref int minY, ref int maxX, ref int maxY)
        {
            if (!n.IsGroup)
            {
                var L = n.Layer;
                if (L.Width > 0 && L.Height > 0)
                {
                    minX = Math.Min(minX, L.Left); minY = Math.Min(minY, L.Top);
                    maxX = Math.Max(maxX, L.Right); maxY = Math.Max(maxY, L.Bottom);
                }
                return;
            }
            foreach (var c in n.Children)
            {
                if (c.Hidden) continue;
                UnionRect(c, ref minX, ref minY, ref maxX, ref maxY);
            }
        }

        private static void Blend(PsdNode group, float[] buf, int bx, int by, int bw, int bh)
        {
            for (int i = group.Children.Count - 1; i >= 0; i--)   // 下 → 上
            {
                var c = group.Children[i];
                if (c.Hidden) continue;
                if (c.IsGroup) Blend(c, buf, bx, by, bw, bh);
                else BlendLayer(c.Layer, buf, bx, by, bw, bh);
            }
        }

        private static void BlendLayer(PsdLayer L, float[] buf, int bx, int by, int bw, int bh)
        {
            if (L.Width <= 0 || L.Height <= 0 || L.R == null || L.G == null || L.B == null) return;
            float op = (L.Opacity / 255f) * (L.FillOpacity / 255f);
            for (int y = 0; y < L.Height; y++)
            {
                int dy = L.Top + y - by;
                if (dy < 0 || dy >= bh) continue;
                for (int x = 0; x < L.Width; x++)
                {
                    int dx = L.Left + x - bx;
                    if (dx < 0 || dx >= bw) continue;
                    int si = y * L.Width + x;
                    float a = (L.A != null ? L.A[si] / 255f : 1f) * op;
                    if (a <= 0f) continue;
                    int di = (dy * bw + dx) * 4;
                    float inv = 1f - a;
                    buf[di] = L.R[si] / 255f * a + buf[di] * inv;
                    buf[di + 1] = L.G[si] / 255f * a + buf[di + 1] * inv;
                    buf[di + 2] = L.B[si] / 255f * a + buf[di + 2] * inv;
                    buf[di + 3] = a + buf[di + 3] * inv;
                }
            }
        }
    }
}
