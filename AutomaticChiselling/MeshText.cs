using System;
using System.Globalization;
using System.IO;

namespace AutomaticChiselling;

/// <summary>
/// Reads the text mesh formats line by line from one small buffer. Text meshes run to hundreds of megabytes and
/// millions of lines: a string per line and per number made gigabytes of garbage for one import.
/// </summary>
internal sealed class MeshText(TextReader reader)
{
	private char[] buffer = new char[1 << 16];

	private int from;

	private int to;

	private bool ended;

	/// <summary>The next line without its end; valid until the next call.</summary>
	public bool Next(out ReadOnlySpan<char> line)
	{
		int seen = 0;
		while (true)
		{
			int i = buffer.AsSpan(from + seen, to - from - seen).IndexOfAny('\n', '\r');
			if (i >= 0)
			{
				line = buffer.AsSpan(from, seen + i);
				// "\r\n" gives an empty line more, which every reader skips anyway.
				from += seen + i + 1;
				return true;
			}
			ModelMemoryWatch.Check();
			seen = to - from;
			if (ended)
			{
				line = buffer.AsSpan(from, seen);
				from = to;
				return seen > 0;
			}
			if (from > 0)
			{
				buffer.AsSpan(from, seen).CopyTo(buffer);
				from = 0;
				to = seen;
			}
			if (to == buffer.Length)
			{
				Array.Resize(ref buffer, buffer.Length * 2);
			}
			int n = reader.Read(buffer, to, buffer.Length - to);
			ended = n <= 0;
			to += Math.Max(n, 0);
		}
	}

	/// <summary>Cuts the next word off the line; empty when there is none.</summary>
	public static ReadOnlySpan<char> Word(ref ReadOnlySpan<char> rest)
	{
		int a = 0;
		while (a < rest.Length && char.IsWhiteSpace(rest[a]))
		{
			a++;
		}
		int b = a;
		while (b < rest.Length && !char.IsWhiteSpace(rest[b]))
		{
			b++;
		}
		ReadOnlySpan<char> word = rest.Slice(a, b - a);
		rest = rest.Slice(b);
		return word;
	}

	/// <summary>Three numbers; false when the line has fewer words.</summary>
	public static bool Three(ReadOnlySpan<char> rest, out ObjVec3 v)
	{
		ReadOnlySpan<char> x = Word(ref rest), y = Word(ref rest), z = Word(ref rest);
		if (z.IsEmpty)
		{
			v = default;
			return false;
		}
		v = new ObjVec3(Number(x), Number(y), Number(z));
		return true;
	}

	public static float Number(ReadOnlySpan<char> s)
	{
		return float.Parse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
	}
}
