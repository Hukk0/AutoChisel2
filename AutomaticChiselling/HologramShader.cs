using Vintagestory.API.Client;

namespace AutomaticChiselling;

public static class HologramShader
{
	public const string Key = "autochisel-hologram";

	// A face of the hologram is 8 bytes (see HologramMesh.Quads); its six vertices are made here.
	// gl_Position is invariant: the hologram is drawn twice and the second pass needs equal depth.
	public const string VertexCode = @"
#version 330 core
invariant gl_Position;

uniform usamplerBuffer uQuads;
uniform mat4 projectionMatrix;
uniform mat4 viewMatrix;
uniform mat4 modelMatrix;
uniform vec3 uChunkWorldPos;
uniform float uCell;

out vec3 localPos;
out vec3 worldPos;

void main()
{
    uvec2 q = texelFetch(uQuads, gl_VertexID / 6).xy;
    int v = gl_VertexID % 6;
    // Corners 0 1 2, 0 2 3 around the face.
    int corner = (v < 3) ? v : ((v == 3) ? 0 : (v - 2));
    float s = (corner == 1 || corner == 2) ? 1.0 : 0.0;
    float t = (corner >= 2) ? 1.0 : 0.0;
    vec3 cell = vec3(float(q.x & 0xFFFFu), float(q.x >> 16u), float(q.y & 0xFFFFu));
    float w = float(((q.y >> 16u) & 15u) + 1u);
    float h = float(((q.y >> 20u) & 15u) + 1u);
    int dir = int(q.y >> 24u);
    int axis = dir >> 1;
    float a = (axis == 0) ? s : t;
    float b = (axis == 0) ? t : s;
    if (dir == 1 || dir == 3 || dir == 4)
    {
        a = 1.0 - a;
    }
    a *= w;
    b *= h;
    float up = ((dir & 1) == 0) ? 1.0 : 0.0;
    cell += (axis == 0) ? vec3(up, a, b) : ((axis == 1) ? vec3(a, up, b) : vec3(a, b, up));
    localPos = cell * uCell;
    worldPos = localPos + uChunkWorldPos;
    gl_Position = projectionMatrix * viewMatrix * modelMatrix * vec4(localPos, 1.0);
}
";

	public const string FragmentCode = @"
#version 330 core
in vec3 localPos;
in vec3 worldPos;

uniform float uMinY;
uniform float uHeight;
uniform float uTime;
uniform vec3 uColorA;
uniform vec3 uColorB;
uniform float uSpeedBlocksPerSec;
uniform float uAlphaScale;

out vec4 fragColor;

void main()
{
    vec3 dx = dFdx(localPos);
    vec3 dy = dFdy(localPos);
    vec3 normal = normalize(cross(dx, dy));

    float brightness = 1.0;
    if (abs(normal.y) > 0.5) {
        brightness = (normal.y > 0.0) ? 1.2 : 0.7;
    } else {
        if (abs(normal.x) > abs(normal.z)) brightness = 0.9;
        else brightness = 1.0;
    }

    float localY = worldPos.y - uMinY;
    float phase = localY / max(uHeight, 0.0001);
    float offset = uTime * uSpeedBlocksPerSec / max(uHeight, 0.0001);
    float tGrad = abs(fract(phase + offset) * 2.0 - 1.0);
    vec3 dynamicColor = mix(uColorA, uColorB, tGrad);
    vec4 finalColor = vec4(dynamicColor, 120.0 / 255.0 * uAlphaScale);
    finalColor.rgb *= brightness;
    fragColor = finalColor;
}
";

	public static IShaderProgram Register(ICoreClientAPI capi)
	{
		IShaderProgram shaderProgram = capi.Shader.NewShaderProgram();
		shaderProgram.VertexShader = capi.Shader.NewShader(EnumShaderType.VertexShader);
		shaderProgram.FragmentShader = capi.Shader.NewShader(EnumShaderType.FragmentShader);
		shaderProgram.VertexShader.Code = VertexCode;
		shaderProgram.FragmentShader.Code = FragmentCode;
		capi.Shader.RegisterMemoryShaderProgram("autochisel-hologram", shaderProgram);
		if (!shaderProgram.Compile())
		{
			capi.Logger.Warning("[AutoChisel] Hologram shader failed to compile");
			return null;
		}
		return shaderProgram;
	}
}
