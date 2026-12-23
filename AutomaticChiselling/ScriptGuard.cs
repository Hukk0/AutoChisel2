using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace AutomaticChiselling;

/// <summary>
/// What a generator from the catalog may do. The compiled script is looked at, not its text: every type and method
/// it uses from outside stands in the tables of the assembly, however the text wrote it down. Only what is listed here
/// is let through: calculations, collections, text and the mod's API for generators. No files, network, game,
/// reflection or native code. A script can still be slow or use much memory, as any generator.
/// </summary>
internal static class ScriptGuard
{
	private static readonly HashSet<string> Allowed = new HashSet<string>(Names("System",
		"Object ValueType Enum Attribute AttributeUsageAttribute AttributeTargets FlagsAttribute ObsoleteAttribute ParamArrayAttribute "
		+ "Boolean Byte SByte Char Int16 UInt16 Int32 UInt32 Int64 UInt64 Int128 UInt128 IntPtr UIntPtr Half Single Double Decimal String Void "
		+ "Array Math MathF Random Convert BitConverter HashCode Guid DateTime TimeSpan DayOfWeek Index Range Nullable Nullable`1 Lazy`1 "
		+ "Span`1 ReadOnlySpan`1 Memory`1 ReadOnlyMemory`1 MemoryExtensions ArraySegment`1 "
		+ "IComparable IComparable`1 IEquatable`1 IDisposable IFormattable ISpanFormattable IFormatProvider ICloneable IConvertible "
		+ "Comparison`1 Predicate`1 Converter`2 StringComparison StringComparer StringSplitOptions MidpointRounding "
		+ "Exception ArgumentException ArgumentNullException ArgumentOutOfRangeException InvalidOperationException NotSupportedException NotImplementedException "
		+ "IndexOutOfRangeException DivideByZeroException OverflowException ArithmeticException FormatException InvalidCastException NullReferenceException TimeoutException "
		+ "Type RuntimeTypeHandle RuntimeFieldHandle Delegate MulticastDelegate IAsyncResult AsyncCallback Environment Tuple ValueTuple Action")
		.Concat(Enumerable.Range(1, 8).SelectMany(n => new[] { "System.Tuple`" + n, "System.ValueTuple`" + n }))
		.Concat(Enumerable.Range(1, 16).Select(n => "System.Action`" + n))
		.Concat(Enumerable.Range(1, 17).Select(n => "System.Func`" + n))
		.Concat(Names("System.Collections", "IEnumerable IEnumerator ICollection IList IDictionary IDictionaryEnumerator DictionaryEntry IComparer IEqualityComparer IStructuralEquatable IStructuralComparable BitArray"))
		.Concat(Names("System.Collections.Generic",
			"List`1 Dictionary`2 HashSet`1 Queue`1 Stack`1 LinkedList`1 LinkedListNode`1 SortedDictionary`2 SortedList`2 SortedSet`1 PriorityQueue`2 KeyValuePair KeyValuePair`2 "
			+ "IEnumerable`1 IEnumerator`1 ICollection`1 IList`1 IDictionary`2 ISet`1 IReadOnlyCollection`1 IReadOnlyList`1 IReadOnlyDictionary`2 IReadOnlySet`1 "
			+ "IComparer`1 IEqualityComparer`1 Comparer`1 EqualityComparer`1 CollectionExtensions KeyNotFoundException"))
		.Concat(Names("System.Collections.ObjectModel", "ReadOnlyCollection`1 Collection`1 ReadOnlyDictionary`2"))
		.Concat(Names("System.Collections.Concurrent", "ConcurrentDictionary`2 ConcurrentBag`1 ConcurrentQueue`1 ConcurrentStack`1"))
		.Concat(Names("System.Linq", "Enumerable IGrouping`2 ILookup`2 Lookup`2 IOrderedEnumerable`1"))
		.Concat(Names("System.Text", "StringBuilder Encoding UTF8Encoding"))
		.Concat(Names("System.Globalization", "CultureInfo NumberStyles NumberFormatInfo UnicodeCategory CharUnicodeInfo"))
		.Concat(Names("System.Numerics", "Vector2 Vector3 Vector4 Quaternion Matrix3x2 Matrix4x4 Plane BitOperations BigInteger Complex"))
		.Concat(Names("System.Threading", "Interlocked Monitor ThreadLocal`1"))
		.Concat(Names("System.Threading.Tasks", "Parallel ParallelLoopResult ParallelLoopState ParallelOptions"))
		.Concat(Names("System.Diagnostics", "DebuggerBrowsableAttribute DebuggerBrowsableState DebuggerHiddenAttribute DebuggerDisplayAttribute DebuggableAttribute"))
		.Concat(Names("System.Reflection", "DefaultMemberAttribute"))
		// What the compiler writes by itself.
		.Concat(Names("System.Runtime.CompilerServices",
			"CompilerGeneratedAttribute CompilationRelaxationsAttribute RuntimeCompatibilityAttribute ExtensionAttribute TupleElementNamesAttribute IteratorStateMachineAttribute "
			+ "IsReadOnlyAttribute IsByRefLikeAttribute IsExternalInit IsVolatile NullableAttribute NullableContextAttribute ParamCollectionAttribute PreserveBaseOverridesAttribute "
			+ "RequiredMemberAttribute CompilerFeatureRequiredAttribute ScopedRefAttribute RefSafetyRulesAttribute DefaultInterpolatedStringHandler ITuple SwitchExpressionException "
			+ "RuntimeHelpers MethodImplAttribute MethodImplOptions"))
		.Concat(Names("System.Runtime.InteropServices", "InAttribute"))
		.Concat(Names("System.Diagnostics.CodeAnalysis", "SetsRequiredMembersAttribute"))
		.Concat(Names("AutomaticChiselling", "IShapeGenerator ShapeParameter ParameterType GeneratorAction GeneratedShape RowRuns GeneratorTools ParamExtensions Lang VoxelConstants")));

	/// <summary>Of these types only the listed members.</summary>
	private static readonly Dictionary<string, string[]> Members = new Dictionary<string, string[]>
	{
		["System.Type"] = new[] { "GetTypeFromHandle", "op_Equality", "op_Inequality" },
		["System.RuntimeTypeHandle"] = Array.Empty<string>(),
		["System.RuntimeFieldHandle"] = Array.Empty<string>(),
		["System.Delegate"] = new[] { "Combine", "Remove", "op_Equality", "op_Inequality" },
		["System.MulticastDelegate"] = new[] { ".ctor", "op_Equality", "op_Inequality" },
		["System.Environment"] = new[] { "get_NewLine", "get_ProcessorCount", "get_TickCount", "get_TickCount64", "get_CurrentManagedThreadId" },
		["System.Runtime.CompilerServices.RuntimeHelpers"] = new[] { "InitializeArray", "CreateSpan", "GetSubArray", "EnsureSufficientExecutionStack" },
		["AutomaticChiselling.Lang"] = new[] { "L", "T", "get_IsRussian" }
	};

	/// <summary>Types of these namespaces the compiler puts into the script itself. Others there would be a disguise: the runtime knows some by name only.</summary>
	private static readonly HashSet<string> Embedded = new HashSet<string>(Names("System.Runtime.CompilerServices",
			"NullableAttribute NullableContextAttribute NullablePublicOnlyAttribute RefSafetyRulesAttribute IsReadOnlyAttribute IsByRefLikeAttribute IsUnmanagedAttribute ScopedRefAttribute ParamCollectionAttribute IsExternalInit")
		.Concat(Names("Microsoft.CodeAnalysis", "EmbeddedAttribute")));

	private static IEnumerable<string> Names(string ns, string names) => names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => ns + "." + n);

	/// <summary>What the compiled script uses and may not, in the words of its author ("System.IO.File"); empty when it is fine.</summary>
	public static List<string> Forbidden(byte[] assembly)
	{
		SortedSet<string> bad = new SortedSet<string>(StringComparer.Ordinal);
		using PEReader pe = new PEReader(new MemoryStream(assembly));
		MetadataReader r = pe.GetMetadataReader();
		foreach (TypeReferenceHandle h in r.TypeReferences)
		{
			if (!Allowed.Contains(Outer(r, h)))
			{
				bad.Add(Shown(Outer(r, h)));
			}
		}
		foreach (MemberReferenceHandle h in r.MemberReferences)
		{
			MemberReference m = r.GetMemberReference(h);
			string name = r.GetString(m.Name);
			string type = (m.Parent.Kind == HandleKind.TypeReference) ? Outer(r, (TypeReferenceHandle)m.Parent) : null;
			// Vector.LoadUnsafe and the like: past the ends of an array without the word "unsafe".
			if ((type != null && Members.TryGetValue(type, out string[] only) && Array.IndexOf(only, name) < 0) || name.Contains("Unsafe") || name.Contains("Dangerous") || m.Parent.Kind == HandleKind.ModuleReference)
			{
				bad.Add(Shown(type) + "." + name);
			}
		}
		foreach (TypeDefinitionHandle h in r.TypeDefinitions)
		{
			TypeDefinition t = r.GetTypeDefinition(h);
			string ns = r.GetString(t.Namespace), name = r.GetString(t.Name);
			if ((ns.Split('.')[0] is "System" or "Microsoft") && !Embedded.Contains(ns + "." + name))
			{
				bad.Add(ns + "." + name);
			}
			// Fields laid over each other would turn one object into another.
			if (t.GetFields().Any(f => r.GetFieldDefinition(f).GetOffset() >= 0))
			{
				bad.Add("FieldOffset");
			}
			bool isDelegate = t.BaseType.Kind == HandleKind.TypeReference && Outer(r, (TypeReferenceHandle)t.BaseType) == "System.MulticastDelegate";
			foreach (MethodDefinitionHandle mh in t.GetMethods())
			{
				MethodDefinition m = r.GetMethodDefinition(mh);
				bool bodiless = m.RelativeVirtualAddress == 0 && (m.Attributes & MethodAttributes.Abstract) == 0;
				if ((bodiless && !isDelegate) || (m.Attributes & MethodAttributes.PinvokeImpl) != 0)
				{
					bad.Add("extern " + r.GetString(m.Name));
				}
			}
		}
		if (System.Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetTableRowCount(r, System.Reflection.Metadata.Ecma335.TableIndex.ModuleRef) > 0)
		{
			bad.Add("DllImport");
		}
		return bad.ToList();
	}

	/// <summary>Full name of the type, of the outermost one when it is nested.</summary>
	private static string Outer(MetadataReader r, TypeReferenceHandle h)
	{
		TypeReference t = r.GetTypeReference(h);
		while (t.ResolutionScope.Kind == HandleKind.TypeReference)
		{
			t = r.GetTypeReference((TypeReferenceHandle)t.ResolutionScope);
		}
		return r.GetString(t.Namespace) + "." + r.GetString(t.Name);
	}

	private static string Shown(string type) => (type ?? "?").Split('`')[0];
}
