namespace AutomaticChiselling;

public enum ParameterType
{
	Slider,
	Checkbox,
	Dropdown,
	TextInput,
	/// <summary>A block or item chosen by typing its name (value "block:domain:path" / "item:domain:path").</summary>
	ItemPicker
}
