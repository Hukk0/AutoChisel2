namespace AutomaticChiselling;

public class ShapeParameter
{
	public string Id;

	public string Label;

	public ParameterType Type = ParameterType.Slider;

	public object Default;

	public int Min = 1;

	/// <summary>16384 voxels = 1024 blocks, the largest model side.</summary>
	public int Max = 16384;

	public int MaxLength = 256;

	public string Placeholder = "";

	/// <summary>Values stored in the parameters (stable, used by Generate()).</summary>
	public string[] DropdownValues;

	/// <summary>
	/// Optional text shown for each dropdown value (same length as DropdownValues), e.g. a
	/// translation. The stored value stays the same whatever language the UI uses.
	/// </summary>
	public string[] DropdownLabels;

	/// <summary>
	/// A TextInput that holds a number: above 0 it gets "-" and "+" buttons that move the value by this step
	/// (to the next multiple of it), kept within NumMin..NumMax. The value can still be typed.
	/// </summary>
	public double Step;

	/// <summary>With Step: the step grows with the value — Step at 1…10, ten times more at 10…100, a tenth at
	/// 0.1…1 (never below NumMin when that is above 0).</summary>
	public bool StepGrows;

	public double NumMin = double.MinValue;

	public double NumMax = double.MaxValue;
}
