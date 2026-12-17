using System;
using System.IO;

namespace AutomaticChiselling;

/// <summary>
/// Conversions between the two model files: a .vox into the compact format (checked against the original
/// before it is reported as done) and any model into a plain .vox for MagicaVoxel and other tools.
/// </summary>
public static class ModelConvert
{
	public sealed class Result
	{
		public string FilePath;

		public long Voxels;

		public long SizeBefore;

		public long SizeAfter;

		internal Func<VoxelsStorage> CardSource;
	}

	/// <summary>
	/// Writes <paramref name="compactPath"/> with the voxels, palette and block-grid flag of a .vox, then
	/// reads it back and compares it with the original voxel for voxel. On any difference the new file is
	/// removed and an exception says so; the .vox is never touched.
	/// </summary>
	public static Result VoxToCompact(string voxPath, string compactPath, Action<float> progress = null)
		=> VoxToCompact(voxPath, compactPath, progress, false);

	internal static Result VoxToCompact(string voxPath, string compactPath, Action<float> progress, bool prepareCard)
	{
		SourceVoxels src = VoxelsStorage.ReadVoxSource(voxPath, out byte[][] palette, out bool aligned, Part(progress, 0f, 0.5f));
		if (src.Count == 0)
		{
			throw new InvalidDataException("The .vox has no voxels");
		}
		CompactModelFile.Write(compactPath, src, palette, aligned, "vox", Part(progress, 0.5f, 0.8f));
		try
		{
			SourceVoxels back = CompactModelFile.Read(compactPath, out CompactModelFile.Info info, Part(progress, 0.8f, 0.9f));
			bool same = back.Count == src.Count && info.BlockAligned == aligned && back.VoxelHash(0, 0, 0) == src.VoxelHash(0, 0, 0);
			for (int i = 0; i < 256 && same; i++)
			{
				same = info.Palette[i].AsSpan().SequenceEqual(palette[i]);
			}
			if (!same)
			{
				throw new InvalidDataException("The compact file does not match the .vox");
			}
		}
		catch
		{
			try
			{
				File.Delete(compactPath);
			}
			catch
			{
			}
			throw;
		}
		progress?.Invoke(1f);
		return new Result
		{
			FilePath = compactPath,
			CardSource = prepareCard ? () => VoxelsStorage.FromSource(src, Path.GetFileNameWithoutExtension(compactPath),
				palette: palette, aligned: aligned) : null,
			Voxels = src.Count,
			SizeBefore = new FileInfo(voxPath).Length,
			SizeAfter = new FileInfo(compactPath).Length
		};
	}

	/// <summary>Writes a model (compact or .vox) as a plain .vox.</summary>
	public static Result ToVox(string modelPath, string voxPath, Action<float> progress = null)
	{
		SourceVoxels src;
		byte[][] palette;
		bool aligned;
		if (CompactModelFile.IsCompact(modelPath))
		{
			src = CompactModelFile.Read(modelPath, out CompactModelFile.Info info, Part(progress, 0f, 0.1f));
			palette = info.Palette;
			aligned = info.BlockAligned;
		}
		else
		{
			src = VoxelsStorage.ReadVoxSource(modelPath, out palette, out aligned, Part(progress, 0f, 0.1f));
		}
		Directory.CreateDirectory(Path.GetDirectoryName(voxPath));
		VoxFileWriter.WriteSource(voxPath, src, palette, aligned, Part(progress, 0.1f, 1f));
		return new Result
		{
			FilePath = voxPath,
			Voxels = src.Count,
			SizeBefore = new FileInfo(modelPath).Length,
			SizeAfter = new FileInfo(voxPath).Length
		};
	}

	private static Action<float> Part(Action<float> progress, float from, float to)
	{
		if (progress == null)
		{
			return null;
		}
		return delegate (float f)
		{
			progress(from + (to - from) * Math.Clamp(f, 0f, 1f));
		};
	}
}
