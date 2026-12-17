using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using OpenTK.Graphics.OpenGL;

namespace MemoryStand;

/// <summary>What the process and the graphics card hold.</summary>
internal static class Mem
{
	[StructLayout(LayoutKind.Sequential)]
	private struct Counters
	{
		public uint cb, PageFaultCount;

		public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage;
	}

	[DllImport("kernel32.dll")]
	private static extern bool K32GetProcessMemoryInfo(IntPtr process, out Counters c, int size);

	/// <summary>Private bytes of the process (managed heap, driver, everything).</summary>
	public static long Private
	{
		get
		{
			K32GetProcessMemoryInfo(-1, out Counters c, Marshal.SizeOf<Counters>());
			return (long)c.PrivateUsage;
		}
	}

	private static long peak;

	private static volatile bool sampling;

	private static Thread sampler;

	public static void StartPeak()
	{
		peak = Private;
		sampling = true;
		sampler = new Thread(() =>
		{
			while (sampling)
			{
				peak = Math.Max(peak, Private);
				Thread.Sleep(2);
			}
		})
		{
			IsBackground = true,
			Priority = ThreadPriority.Highest
		};
		sampler.Start();
	}

	public static long StopPeak()
	{
		sampling = false;
		sampler.Join();
		return peak;
	}

	/// <summary>Live GL objects and the bytes of their storage, counted by asking the driver about every name.</summary>
	public static (int objects, long buffers, long textures) Card()
	{
		int n = 0;
		long buf = 0, tex = 0;
		int b = GL.GenBuffer(), v = GL.GenVertexArray(), t = GL.GenTexture();
		GL.DeleteBuffer(b);
		GL.DeleteVertexArray(v);
		GL.DeleteTexture(t);
		int max = Math.Max(20000, Math.Max(b, Math.Max(v, t)) + 1000);
		GL.GetInteger(GetPName.ArrayBufferBinding, out int pb);
		GL.GetInteger(GetPName.TextureBinding2D, out int pt);
		for (int i = 1; i < max; i++)
		{
			if (GL.IsBuffer(i))
			{
				n++;
				GL.BindBuffer(BufferTarget.ArrayBuffer, i);
				GL.GetBufferParameter(BufferTarget.ArrayBuffer, BufferParameterName.BufferSize, out int size);
				buf += size;
			}
			if (GL.IsVertexArray(i))
			{
				n++;
			}
			if (GL.IsFramebuffer(i))
			{
				n++;
			}
			if (GL.IsRenderbuffer(i))
			{
				n++;
			}
			if (GL.IsTexture(i))
			{
				n++;
				GL.BindTexture(TextureTarget.Texture2D, i);
				if (GL.GetError() != ErrorCode.NoError)
				{
					continue;       // a buffer texture: its storage is counted as the buffer
				}
				GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureWidth, out int w);
				GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureHeight, out int h);
				tex += 4L * w * h;
			}
		}
		GL.BindBuffer(BufferTarget.ArrayBuffer, pb);
		GL.BindTexture(TextureTarget.Texture2D, pt);
		return (n, buf, tex);
	}

	/// <summary>Managed memory that is really in use (after full collections).</summary>
	public static long Live()
	{
		GC.Collect(2, GCCollectionMode.Forced, true, false);
		GC.WaitForPendingFinalizers();
		GC.Collect(2, GCCollectionMode.Forced, true, false);
		return GC.GetTotalMemory(false);
	}

	public static string MB(long b) => (b / 1048576.0).ToString("N0", CultureInfo.InvariantCulture);

	public static void Head()
	{
		Console.WriteLine($"{"MB",-50}{"sec",7}{"heap live",11}{"process",9}{"peak",8}{"GL",7}{"GL obj",8}");
	}

	/// <param name="peakPriv">Highest process memory while the step ran.</param>
	public static void Row(string step, double sec, long peakPriv)
	{
		long live = Live();
		long priv = Private;
		var card = Card();
		Console.WriteLine($"{step,-50}{sec,7:0.00}{MB(live),11}{MB(priv),9}{MB(peakPriv),8}{MB(card.buffers + card.textures),7}{card.objects,8}");
	}
}
