namespace MatSharpLib.Runtime;

/// <summary>Subscripting for every value kind: A(i), A(i,j,...), A(mask), A(:), assignment with growth, and deletion.</summary>
public static class Indexer
{
    const string BadIndex = "Array indices must be positive integers or logical values.";

    // Resolves one index operand against a dimension of length len. max = largest zero-based position (or -1).
    static int[] Positions(MValue ix, int len, int pos, int nIdx, out int[] shape, out int max)
    {
        if (ix is MColon)
        {
            var r = new int[len];
            for (int i = 0; i < len; i++) r[i] = i;
            shape = new[] { len, 1 };
            max = len - 1;
            return r;
        }
        if (ix is not Mat m)
            throw new MatException("MATLAB:badsubscript", $"Subscript indices must be real positive integers or logicals (got {ix.ClassName}).");

        if (m.IsLogical)
        {
            int cnt = 0;
            for (int i = 0; i < m.Re.Length; i++) if (m.Re[i] != 0) cnt++;
            var r = new int[cnt];
            int k = 0;
            for (int i = 0; i < m.Re.Length; i++) if (m.Re[i] != 0) r[k++] = i;
            shape = m.Dims.Length == 2 && m.Dims[0] == 1 && m.Dims[1] != 1 ? new[] { 1, cnt } : new[] { cnt, 1 };
            max = cnt == 0 ? -1 : r[^1];
            return r;
        }

        var res = new int[m.Re.Length];
        max = -1;
        for (int i = 0; i < res.Length; i++)
        {
            double v = m.Re[i];
            if (v < 1 || v != Math.Floor(v) || double.IsInfinity(v) || double.IsNaN(v))
            {
                string where = nIdx > 1 ? $"Index in position {pos + 1} is invalid. " : "Index is invalid. ";
                throw new MatException("MATLAB:badsubscript", where + BadIndex);
            }
            int p = (int)v - 1;
            res[i] = p;
            if (p > max) max = p;
        }
        shape = m.Dims;
        return res;
    }

    static int[] LinearShape(MValue src, MValue ix, int[] ixShape, int count)
    {
        if (ix is MColon) return new[] { count, 1 };
        bool ixVec = ixShape.Length == 2 && (ixShape[0] == 1 || ixShape[1] == 1);
        bool srcVec = src.Dims.Length == 2 && (src.Dims[0] == 1 || src.Dims[1] == 1) && src.Numel != 1;
        if (ixVec && srcVec) return src.Dims[0] == 1 ? new[] { 1, count } : new[] { count, 1 };
        return ixShape;
    }

    static int[] Offsets(int[][] pos, int[] fd)
    {
        int k = pos.Length;
        int total = 1;
        foreach (var p in pos) total *= p.Length;
        var offs = new int[total];
        if (total == 0) return offs;
        var stride = new int[k];
        int s = 1;
        for (int d = 0; d < k; d++) { stride[d] = s; s *= fd[d]; }
        var ctr = new int[k];
        for (int i = 0; i < total; i++)
        {
            int o = 0;
            for (int d = 0; d < k; d++) o += pos[d][ctr[d]] * stride[d];
            offs[i] = o;
            for (int d = 0; d < k; d++)
            {
                if (++ctr[d] < pos[d].Length) break;
                ctr[d] = 0;
            }
        }
        return offs;
    }

    public static MValue Read(MValue v, MValue[] idx)
    {
        if (idx.Length == 0) return v;
        if (idx.Length == 1)
        {
            int n = v.Numel;
            var pos = Positions(idx[0], n, 0, 1, out var shape, out int max);
            if (max >= n)
                throw new MatException("MATLAB:badsubscript", $"Index exceeds the number of array elements. Index must not exceed {n}.");
            return v.Gather(pos, LinearShape(v, idx[0], shape, pos.Length));
        }

        int k = idx.Length;
        var fd = Dm.Fold(v.Dims, k);
        var ps = new int[k][];
        var rd = new int[k];
        for (int d = 0; d < k; d++)
        {
            ps[d] = Positions(idx[d], fd[d], d, k, out _, out int max);
            if (max >= fd[d])
                throw new MatException("MATLAB:badsubscript", $"Index in position {d + 1} exceeds array bounds. Index must not exceed {fd[d]}.");
            rd[d] = ps[d].Length;
        }
        return v.Gather(Offsets(ps, fd), rd);
    }

    static bool IsEmptyDouble(MValue v) => v is Mat { Class: MClass.Double } m && m.Re.Length == 0;

    /// <summary>A(idx) = rhs. The target must be exclusively owned by the caller (it may be mutated or replaced by a resized copy).</summary>
    public static MValue Assign(MValue target, MValue[] idx, MValue rhs)
    {
        // empty [] on the left takes the kind of the right-hand side
        if (target.Numel == 0 && IsEmptyDouble(target))
        {
            if (rhs is MCell) target = new MCell(new[] { 0, 0 }, Array.Empty<MValue>());
            else if (rhs is MStruct) target = new MStruct(new[] { 0, 0 });
            else if (rhs is Mat rm0 && rm0.Class is not (MClass.Double or MClass.Logical)) target = new Mat(rm0.Class, new[] { 0, 0 }, Array.Empty<double>());
        }

        if (target is Mat tm && rhs is Mat rm)
        {
            // logical (and char holding numbers) targets are promoted when a wider value arrives
            if (tm.Class == MClass.Logical && rm.Class != MClass.Logical) target = tm = tm.ConvertTo(rm.Class == MClass.Char ? MClass.Double : rm.Class);
            if (tm.Class == MClass.Double && rm.Im != null && tm.Im == null) { /* SetFrom allocates Im */ }
        }
        else if (target is Mat && rhs is MCell)
            throw new MatException("MATLAB:UndefinedFunction", "Conversion to double from cell is not possible.");
        else if (target is MCell && rhs is not MCell)
            throw new MatException("MATLAB:UndefinedFunction", $"Conversion to cell from {rhs.ClassName} is not possible.");
        else if (target is MStruct && rhs is not MStruct)
            throw new MatException("MATLAB:UndefinedFunction", $"Conversion to struct from {rhs.ClassName} is not possible.");
        else if (target is Mat && rhs is MStruct)
            throw new MatException("MATLAB:UndefinedFunction", "Conversion to double from struct is not possible.");
        else if (target is MFunc || rhs is MFunc)
            throw new MatException("MATLAB:UndefinedFunction", "Invalid assignment involving a function handle.");

        int k = idx.Length;
        int[] newDims;
        int[][] ps = new int[k][];
        int[] fd;

        if (k == 1)
        {
            int n = target.Numel;
            ps[0] = Positions(idx[0], n, 0, 1, out _, out int max);
            if (max >= n)
            {
                var d = target.Dims;
                if (d.Length == 2 && (d[0] == 1 || n == 0)) newDims = new[] { 1, max + 1 };
                else if (d.Length == 2 && d[1] == 1) newDims = new[] { max + 1, 1 };
                else throw new MatException("MATLAB:index:ambiguousGrow", "Attempt to grow array along ambiguous dimension.");
                target = n == 0 ? target.Reshape(new[] { 0, 0 }).Resize(newDims) : target.Resize(newDims);
            }
            fd = new[] { target.Numel };
        }
        else
        {
            fd = Dm.Fold(target.Dims, k);
            var need = (int[])fd.Clone();
            for (int d = 0; d < k; d++)
            {
                int len = fd[d];
                if (idx[d] is MColon && len == 0 && target.Numel == 0)
                {
                    // A(:,j) = col on an empty A: the colon takes the size of the right-hand side
                    int rl = rhs.Numel == 1 ? 1 : (d < rhs.Dims.Length ? rhs.Dims[d] : 1);
                    if (d == k - 1 && k < rhs.Dims.Length) rl = Dm.Numel(rhs.Dims[d..]);
                    len = rl;
                    need[d] = len;
                }
                ps[d] = Positions(idx[d], len, d, k, out _, out int max);
                if (max + 1 > need[d]) need[d] = max + 1;
            }
            bool grow = false;
            for (int d = 0; d < k; d++) if (need[d] != fd[d]) grow = true;
            if (grow)
            {
                if (target.Dims.Length > k && need[k - 1] != fd[k - 1])
                    throw new MatException("MATLAB:index:ambiguousGrow", "Attempt to grow array along ambiguous dimension.");
                // growth keeps trailing dims beyond k untouched
                var nd = new int[Math.Max(k, target.Dims.Length)];
                for (int d = 0; d < nd.Length; d++) nd[d] = d < k ? need[d] : target.Dims[d];
                target = target.Resize(nd);
                fd = Dm.Fold(target.Dims, k);
            }
        }

        var offs = Offsets(ps, fd);
        if (rhs.Numel != 1 && rhs.Numel != offs.Length)
            throw new MatException("MATLAB:nonConformant",
                k == 1 ? "Unable to perform assignment because the left and right sides have a different number of elements."
                       : $"Unable to perform assignment because the size of the left side is {string.Join("-by-", ps.Select(p => p.Length))} and the size of the right side is {string.Join("-by-", rhs.Dims)}.");
        target.SetFrom(offs, rhs);
        return target;
    }

    /// <summary>A(idx) = [] — removes the addressed elements/slices.</summary>
    public static MValue Delete(MValue target, MValue[] idx)
    {
        int k = idx.Length;
        if (k == 1)
        {
            int n = target.Numel;
            var pos = Positions(idx[0], n, 0, 1, out _, out int max);
            if (max >= n) throw new MatException("MATLAB:badsubscript", $"Index exceeds the number of array elements. Index must not exceed {n}.");
            var del = new bool[n];
            foreach (var p in pos) del[p] = true;
            var keep = new List<int>(n);
            for (int i = 0; i < n; i++) if (!del[i]) keep.Add(i);
            int[] nd;
            if (idx[0] is MColon) nd = new[] { 0, 0 };
            else if (target.Dims.Length == 2 && target.Dims[1] == 1 && target.Dims[0] != 1) nd = new[] { keep.Count, 1 };
            else nd = new[] { 1, keep.Count };
            return target.Gather(keep.ToArray(), nd);
        }

        var fd = Dm.Fold(target.Dims, k);
        int which = -1;
        int[]? delPos = null;
        for (int d = 0; d < k; d++)
        {
            var p = Positions(idx[d], fd[d], d, k, out _, out int max);
            if (max >= fd[d]) throw new MatException("MATLAB:badsubscript", $"Index in position {d + 1} exceeds array bounds. Index must not exceed {fd[d]}.");
            bool full = idx[d] is MColon || (p.Distinct().Count() == fd[d]);
            if (full) continue;
            if (which >= 0) throw new MatException("MATLAB:badsubscript", "A null assignment can have only one non-colon index.");
            which = d; delPos = p;
        }
        if (which < 0)
        {
            // everything selected: result has zero length along the first dimension
            var nd0 = (int[])fd.Clone(); nd0[0] = 0;
            return target.Gather(Array.Empty<int>(), nd0);
        }
        var delSet = new bool[fd[which]];
        foreach (var p in delPos!) delSet[p] = true;
        var keepPos = Enumerable.Range(0, fd[which]).Where(i => !delSet[i]).ToArray();
        var ps = new int[k][];
        var nd2 = (int[])fd.Clone();
        for (int d = 0; d < k; d++)
        {
            ps[d] = d == which ? keepPos : Enumerable.Range(0, fd[d]).ToArray();
            nd2[d] = ps[d].Length;
        }
        return target.Gather(Offsets(ps, fd), nd2);
    }

    /// <summary>Number of elements addressed by an index list (used by cs-list assignment checks).</summary>
    public static int CountAddressed(MValue target, MValue[] idx)
    {
        int k = idx.Length;
        if (k == 1) return Positions(idx[0], target.Numel, 0, 1, out _, out _).Length;
        var fd = Dm.Fold(target.Dims, k);
        int n = 1;
        for (int d = 0; d < k; d++) n *= Positions(idx[d], fd[d], d, k, out _, out _).Length;
        return n;
    }
}
