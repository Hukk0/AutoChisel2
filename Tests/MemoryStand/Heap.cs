using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AutomaticChiselling;

namespace MemoryStand;

/// <summary>Walks everything reachable from the mod, its static fields and the stand, and says who holds the big things.</summary>
internal static class Heap
{
	private sealed class Node
	{
		public object O;

		public Node From;

		public string By;

		public long Own, Total;
	}

	private static readonly Dictionary<Type, (FieldInfo[] refs, bool plain)> types = new Dictionary<Type, (FieldInfo[], bool)>();

	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Report(int top, params object[] roots)
	{
		Dictionary<object, Node> seen = new Dictionary<object, Node>(ReferenceEqualityComparer.Instance);
		List<Node> order = new List<Node>();
		void Add(object o, Node from, string by)
		{
			if (o == null || o is Type || o is Pointer || o is MemberInfo || o is Assembly || o is Thread || o is Module)
			{
				return;
			}
			if (o is string s && string.IsInterned(s) != null)
			{
				return;
			}
			if (seen.ContainsKey(o))
			{
				return;
			}
			Node n = new Node { O = o, From = from, By = by };
			seen[o] = n;
			order.Add(n);
		}
		foreach (object r in roots)
		{
			Add(r, null, r?.GetType().Name);
		}
		foreach (Type t in typeof(ModSettings).Assembly.GetTypes().Where(t => !t.ContainsGenericParameters))
		{
			foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{
				if (!f.IsLiteral && !f.FieldType.IsPointer && f.GetCustomAttribute<ThreadStaticAttribute>() == null)
				{
					object v = null;
					try
					{
						v = f.GetValue(null);
					}
					catch
					{
					}
					Add(v, null, t.Name + "." + f.Name);
				}
			}
		}
		for (int i = 0; i < order.Count; i++)
		{
			Node n = order[i];
			n.Own = n.Total = Size(n.O);
			Visit(n.O, n.O.GetType(), (v, name) => Add(v, n, name));
		}
		// The first way an object was reached by owns it.
		for (int i = order.Count - 1; i >= 0; i--)
		{
			if (order[i].From != null)
			{
				order[i].From.Total += order[i].Total;
			}
		}
		Console.WriteLine($"    reachable: {order.Count:N0} objects, {Mem.MB(order.Sum(n => n.Own))} MB; what holds most:");
		// Not every step of the way down: only where a lot branches off.
		foreach (Node n in order.Where(n => n.Total > 1 << 20).OrderByDescending(n => n.Total - Biggest(order, n)).Take(top))
		{
			Console.WriteLine($"      {n.Total / 1048576.0,7:0.0} MB  {Path(n)}  [{Name(n.O.GetType())}{((n.O is Array a) ? (" " + a.Length) : "")}]");
		}
	}

	private static Dictionary<Node, long> biggest;

	private static List<Node> biggestOf;

	private static long Biggest(List<Node> order, Node n)
	{
		if (biggestOf != order)
		{
			biggestOf = order;
			biggest = new Dictionary<Node, long>();
			foreach (Node c in order)
			{
				if (c.From != null)
				{
					biggest[c.From] = Math.Max(biggest.GetValueOrDefault(c.From), c.Total);
				}
			}
		}
		return biggest.GetValueOrDefault(n);
	}

	private static string Path(Node n)
	{
		List<string> p = new List<string>();
		for (; n != null; n = n.From)
		{
			p.Add(n.By);
		}
		p.Reverse();
		return string.Join(".", (p.Count > 12) ? p.Take(5).Append("…").Concat(p.Skip(p.Count - 6)) : p);
	}

	private static string Name(Type t) => t.IsGenericType ? (t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(Name)) + ">") : t.Name;

	private static long Size(object o)
	{
		Type t = o.GetType();
		if (o is string s)
		{
			return 22 + 2L * s.Length;
		}
		if (o is Array a)
		{
			Type e = t.GetElementType();
			return 24 + a.LongLength * (e.IsValueType ? SizeOf(e) : 8);
		}
		long n = 16;
		for (; t != null && t != typeof(object); t = t.BaseType)
		{
			foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{
				n += f.FieldType.IsValueType ? SizeOf(f.FieldType) : 8;
			}
		}
		return (n + 7) / 8 * 8;
	}

	private static readonly Dictionary<Type, int> sizes = new Dictionary<Type, int>();

	private static int SizeOf(Type t)
	{
		if (!sizes.TryGetValue(t, out int n))
		{
			try
			{
				n = (int)typeof(Unsafe).GetMethod("SizeOf").MakeGenericMethod(t).Invoke(null, null);
			}
			catch
			{
				n = 8;
			}
			sizes[t] = n;
		}
		return n;
	}

	private static bool Plain(Type t)
	{
		return t.IsPrimitive || t.IsEnum || t.IsPointer || t == typeof(string) || t == typeof(decimal) || (t.IsValueType && Fields(t).plain);
	}

	/// <summary>Fields that can lead to other objects.</summary>
	private static (FieldInfo[] refs, bool plain) Fields(Type t)
	{
		if (!types.TryGetValue(t, out (FieldInfo[] refs, bool plain) r))
		{
			types[t] = (Array.Empty<FieldInfo>(), true);
			List<FieldInfo> l = new List<FieldInfo>();
			for (Type b = t; b != null && b != typeof(object) && b != typeof(ValueType); b = b.BaseType)
			{
				foreach (FieldInfo f in b.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
				{
					if (f.FieldType == typeof(string) || (!f.FieldType.IsPointer && !f.FieldType.IsByRefLike && !Plain(f.FieldType)))
					{
						l.Add(f);
					}
				}
			}
			types[t] = r = (l.ToArray(), l.Count == 0);
		}
		return r;
	}

	private static void Visit(object o, Type t, Action<object, string> add)
	{
		if (o is WeakReference || (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(WeakReference<>)))
		{
			return;
		}
		if (o is Array a)
		{
			Type e = t.GetElementType();
			if (e != typeof(string) && Plain(e))
			{
				return;
			}
			foreach (object v in a)
			{
				Value(v, e, "[]", add);
			}
			return;
		}
		foreach (FieldInfo f in Fields(t).refs)
		{
			Value(f.GetValue(o), f.FieldType, f.Name, add);
		}
	}

	private static void Value(object v, Type declared, string name, Action<object, string> add)
	{
		if (v == null)
		{
			return;
		}
		if (declared.IsValueType)
		{
			Visit(v, v.GetType(), (x, n) => add(x, name + "." + n));
		}
		else
		{
			add(v, name);
		}
	}
}
