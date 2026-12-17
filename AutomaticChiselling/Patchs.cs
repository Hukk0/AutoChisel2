using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

internal static class Patchs
{
	private static Harmony harmony;

	private static ICoreClientAPI capi;

	private static FieldInfo poolsField;

	private static FieldInfo capiField;

	private static FieldInfo defaultIndexPoolSizeField;

	private static FieldInfo defaultVertexPoolSizeField;

	private static FieldInfo maxPartsPerPoolField;

	private static FieldInfo customFloatsField;

	private static FieldInfo customShortsField;

	private static FieldInfo customBytesField;

	private static FieldInfo customIntsField;

	private static FieldInfo masterPoolField;

	private static FieldInfo poolOriginField;

	private static FieldInfo dimensionIdField;

	private static bool patchApplied;

	private static bool reflectionCached;

	public static void PatchAll(ICoreClientAPI api)
	{
		if (patchApplied)
		{
			return;
		}
		capi = api;
		try
		{
			harmony = new Harmony("AutomaticChiselling");
			PatchAddModel();
			PatchChiselToolModes();
			patchApplied = true;
		}
		catch (Exception ex)
		{
			capi?.Logger?.Warning("AutoChisel: Harmony patching failed: {0}", ex);
		}
	}

	private static void PatchChiselToolModes()
	{
		MethodInfo method = typeof(ItemChisel).GetMethod("GetToolModes", BindingFlags.Instance | BindingFlags.Public);
		if (!(method == null))
		{
			MethodInfo method2 = typeof(Patchs).GetMethod("GetToolModesFinalizer", BindingFlags.Static | BindingFlags.Public);
			harmony.Patch(method, null, null, null, new HarmonyMethod(method2));
		}
	}

	public static Exception GetToolModesFinalizer(Exception __exception, ref SkillItem[] __result)
	{
		if (__exception is NullReferenceException)
		{
			__result = null;
			return null;
		}
		return __exception;
	}

	public static void UnpatchAll()
	{
		harmony?.UnpatchAll("AutomaticChiselling");
		patchApplied = false;
		// The api of the world being left: a static reference keeps that whole world (chunks, entities) in memory.
		capi = null;
	}

	private static void PatchAddModel()
	{
		MethodInfo method = typeof(MeshDataPoolManager).GetMethod("AddModel", BindingFlags.Instance | BindingFlags.Public);
		if (!(method == null))
		{
			MethodInfo method2 = typeof(Patchs).GetMethod("AddModelPostfix", BindingFlags.Static | BindingFlags.Public);
			harmony.Patch(method, null, new HarmonyMethod(method2));
		}
	}

	private static void CacheReflection()
	{
		if (!reflectionCached)
		{
			Type typeFromHandle = typeof(MeshDataPoolManager);
			Type typeFromHandle2 = typeof(MeshDataPool);
			poolsField = typeFromHandle.GetField("pools", BindingFlags.Instance | BindingFlags.NonPublic);
			capiField = typeFromHandle.GetField("capi", BindingFlags.Instance | BindingFlags.NonPublic);
			defaultIndexPoolSizeField = typeFromHandle.GetField("defaultIndexPoolSize", BindingFlags.Instance | BindingFlags.NonPublic);
			defaultVertexPoolSizeField = typeFromHandle.GetField("defaultVertexPoolSize", BindingFlags.Instance | BindingFlags.NonPublic);
			maxPartsPerPoolField = typeFromHandle.GetField("maxPartsPerPool", BindingFlags.Instance | BindingFlags.NonPublic);
			customFloatsField = typeFromHandle.GetField("customFloats", BindingFlags.Instance | BindingFlags.NonPublic);
			customShortsField = typeFromHandle.GetField("customShorts", BindingFlags.Instance | BindingFlags.NonPublic);
			customBytesField = typeFromHandle.GetField("customBytes", BindingFlags.Instance | BindingFlags.NonPublic);
			customIntsField = typeFromHandle.GetField("customInts", BindingFlags.Instance | BindingFlags.NonPublic);
			masterPoolField = typeFromHandle.GetField("masterPool", BindingFlags.Instance | BindingFlags.NonPublic);
			poolOriginField = typeFromHandle2.GetField("poolOrigin", BindingFlags.Instance | BindingFlags.NonPublic);
			dimensionIdField = typeFromHandle2.GetField("dimensionId", BindingFlags.Instance | BindingFlags.NonPublic);
			reflectionCached = true;
		}
	}

	public static void AddModelPostfix(MeshDataPoolManager __instance, MeshData modeldata, Vec3i modelOrigin, int dimension, Sphere frustumCullSphere, ref ModelDataPoolLocation __result)
	{
		if (__result != null)
		{
			return;
		}
		try
		{
			CacheReflection();
			if (!(poolsField == null) && !(capiField == null) && !(defaultIndexPoolSizeField == null) && !(defaultVertexPoolSizeField == null) && !(maxPartsPerPoolField == null) && !(masterPoolField == null))
			{
				List<MeshDataPool> list = (List<MeshDataPool>)poolsField.GetValue(__instance);
				ICoreClientAPI coreClientAPI = (ICoreClientAPI)capiField.GetValue(__instance);
				int val = (int)defaultVertexPoolSizeField.GetValue(__instance);
				int val2 = (int)defaultIndexPoolSizeField.GetValue(__instance);
				int maxPartsPerPool = (int)maxPartsPerPoolField.GetValue(__instance);
				int num = Math.Max(modeldata.VerticesCount + 1, val);
				int num2 = Math.Max(modeldata.IndicesCount + 1, val2);
				CustomMeshDataPartFloat customFloats = (CustomMeshDataPartFloat)(customFloatsField?.GetValue(__instance));
				CustomMeshDataPartShort customShorts = (CustomMeshDataPartShort)(customShortsField?.GetValue(__instance));
				CustomMeshDataPartByte customBytes = (CustomMeshDataPartByte)(customBytesField?.GetValue(__instance));
				CustomMeshDataPartInt customInts = (CustomMeshDataPartInt)(customIntsField?.GetValue(__instance));
				MeshDataPool meshDataPool = MeshDataPool.AllocateNewPool(coreClientAPI, num * 2, num2 * 2, maxPartsPerPool, customFloats, customShorts, customBytes, customInts);
				poolOriginField?.SetValue(meshDataPool, modelOrigin);
				dimensionIdField?.SetValue(meshDataPool, dimension);
				MeshDataPoolMasterManager meshDataPoolMasterManager = (MeshDataPoolMasterManager)masterPoolField.GetValue(__instance);
				meshDataPoolMasterManager.AddModelDataPool(meshDataPool);
				list.Add(meshDataPool);
				__result = meshDataPool.TryAdd(coreClientAPI, modeldata, modelOrigin, dimension, frustumCullSphere);
				if (__result == null)
				{
					coreClientAPI.World.Logger.Warning("AutoChisel: even an expanded pool could not hold chunk mesh at {0} (#v={1}, #i={2}); chunk may be invisible.", modelOrigin, modeldata.VerticesCount, modeldata.IndicesCount);
				}
			}
		}
		catch (Exception)
		{
		}
	}
}
