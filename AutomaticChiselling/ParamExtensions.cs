using System.Collections.Generic;

namespace AutomaticChiselling;

public static class ParamExtensions
{
	public static int GetInt(this Dictionary<string, object> p, string id, int def = 0)
	{
		if (!p.TryGetValue(id, out var value) || value == null)
		{
			return def;
		}
		if (value is int result)
		{
			return result;
		}
		if (value is long num)
		{
			return (int)num;
		}
		if (value is bool flag)
		{
			return flag ? 1 : 0;
		}
		int.TryParse(value.ToString(), out var result2);
		return result2;
	}

	public static bool GetBool(this Dictionary<string, object> p, string id, bool def = false)
	{
		if (!p.TryGetValue(id, out var value) || value == null)
		{
			return def;
		}
		if (value is bool result)
		{
			return result;
		}
		if (value is int num)
		{
			return num != 0;
		}
		bool.TryParse(value.ToString(), out var result2);
		return result2;
	}

	public static string GetString(this Dictionary<string, object> p, string id, string def = "")
	{
		if (!p.TryGetValue(id, out var value) || value == null)
		{
			return def;
		}
		return value.ToString();
	}
}
