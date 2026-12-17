namespace AutomaticChiselling;

/// <summary>A struct: a mesh holds millions of them, and as separate objects they took twice the memory.</summary>
public struct ObjTriangle
{
	public int P0;

	public int P1;

	public int P2;

	public int UV0;

	public int UV1;

	public int UV2;

	public int MaterialIdx;
}
