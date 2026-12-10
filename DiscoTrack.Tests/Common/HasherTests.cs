using DiscoTrack.Common;

namespace DiscoTrack.Tests.Common;

public class HasherTests
{
	[Fact]
	public void The_same_parts_in_the_same_order_give_the_same_hash()
	{
		Assert.Equal(Hasher.Hash(["Tool", "Lateralus"]), Hasher.Hash(["Tool", "Lateralus"]));
	}

	[Fact]
	public void Other_parts_or_another_order_give_another_hash()
	{
		var hash = Hasher.Hash(["Tool", "Lateralus"]);

		Assert.NotEqual(hash, Hasher.Hash(["Lateralus", "Tool"]));
		Assert.NotEqual(hash, Hasher.Hash(["Tool", "Lateralus", "2001"]));
		Assert.NotEqual(hash, Hasher.Hash(["ToolLateralus"]));
	}

	[Fact]
	public void A_part_that_is_missing_is_told_apart_from_one_that_is_empty()
	{
		Assert.NotEqual(Hasher.Hash(["Tool", null]), Hasher.Hash(["Tool", ""]));
	}
}
