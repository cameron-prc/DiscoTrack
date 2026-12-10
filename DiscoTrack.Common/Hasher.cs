using System.Security.Cryptography;
using System.Text;

namespace DiscoTrack.Common;

public static class Hasher
{
	/// <summary>
	/// A hash of the parts in the order given. The same parts always give the same hash,
	/// and a part that is missing is told apart from one that is empty.
	/// </summary>
	public static string Hash(IEnumerable<string?> parts)
	{
		var content = string.Join('\u001f', parts.Select(part => part ?? "\u0000"));

		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
	}
}
