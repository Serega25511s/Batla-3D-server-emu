namespace Batla.Server.Services;

internal static class StarterAccountCatalog
{
    public const int DefaultSelectedRobotClass = 1;
    public const string DefaultPallet = "0_0.png";
    public const string DefaultSmile = "smile_00_00";

    public static readonly IReadOnlyList<StarterRobotClass> RobotClasses =
    [
        new(
            RobotClass: 1,
            Configuration:
                "100001|200001|900001|300001|400001|700001|0|0|0|0|0|0",
            DeviceIds:
            [
                100001,
                200001,
                900001,
                300001,
                400001,
                700001
            ]),
        new(
            RobotClass: 2,
            Configuration:
                "110000|210001|910000|310000|410000|510000|0|0|0|0|0|0",
            DeviceIds:
            [
                110000,
                210001,
                910000,
                310000,
                410000,
                510000
            ]),
        new(
            RobotClass: 3,
            Configuration:
                "120001|220001|620001|320001|420001|9920000|0|0|0|0|0|0",
            DeviceIds:
            [
                120001,
                220001,
                620001,
                320001,
                420001,
                9920000
            ])
    ];

    public static readonly IReadOnlyList<int> BaseWeaponIds =
    [
        1, 2, 3, 4, 6, 7, 9, 13, 14, 15,
        1001, 1002, 1003, 1004, 1006, 1007, 1009, 1013, 1014,
        2001, 2002, 2003, 2004, 2006, 2007, 2009, 2013, 2014
    ];

    public static readonly IReadOnlyList<int> InventoryItemIds =
        [10000, 10001, 10002, 10003, 10004, 10005];
}

internal sealed record StarterRobotClass(
    int RobotClass,
    string Configuration,
    IReadOnlyList<int> DeviceIds);
