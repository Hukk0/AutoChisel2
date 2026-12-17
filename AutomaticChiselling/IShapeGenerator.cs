using System.Collections.Generic;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

public interface IShapeGenerator
{
	/// <summary>Stable identifier (saved with chisel progress). Keep it the same across languages.</summary>
	string Name { get; }

	/// <summary>Name shown in the UI; may be translated. Defaults to <see cref="Name"/>.</summary>
	string DisplayName => Name;

	string Description { get; }

	ShapeParameter[] Parameters { get; }

	string AssetFolderName => null;

	GeneratorAction Action => GeneratorAction.Save;

	bool SupportsColorPicker => false;

	/// <summary>Called on the main thread before <see cref="Generate"/> (which may run in the background), to read game data.</summary>
	void PrepareOnMainThread(ICoreClientAPI capi, Dictionary<string, object> parameters)
	{
	}

	GeneratedShape Generate(Dictionary<string, object> parameters);
}
