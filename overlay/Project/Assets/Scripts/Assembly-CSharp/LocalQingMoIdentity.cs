internal static class LocalQingMoIdentity
{
	internal const uint Uid = 909999;
	internal const string Name = "QingMo";
	internal const string Account = "local-system:qingmo";

	internal static bool Matches(uint uid, string account)
	{
		return uid == Uid && account == Account;
	}
}
