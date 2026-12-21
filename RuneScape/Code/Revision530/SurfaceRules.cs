namespace RuneScape;

internal static class SurfaceRules
{
    public static byte Floor(int id) => id switch
    {
        66 or 99 or 123 or 128 or 129 or 154 or 181 or 197 or 300 or 328 => 4,
        348 or 425 or 496 or 499 or 504 or 506 or 510 or 512 or 602 or 612 => 4,
        276 or 312 or 495 or 519 or 520 => 3,
        301 or 492 or 507 => 7,
        595 => 1,
        _ => 0,
    };

    public static byte Model(int id) => id switch
    {
        639 or 966 or 967 or 968 or 977 or 978 or 982 or 993 or 998 or 1009 => 1,
        1010 or 1011 or 1012 or 1013 or 1089 or 1170 or 1185 or 1271 or 1402 or 1570 => 1,
        1571 or 1605 or 1629 or 1637 or 1640 or 1643 or 1676 or 1687 or 1702 or 1715 => 1,
        1716 or 1719 or 2132 or 2134 or 2135 or 3453 or 4326 or 5187 or 5356 or 5358 => 1,
        5359 or 5361 or 5492 or 5496 or 5499 or 5528 or 5530 or 5582 or 7373 or 7374 => 1,
        7375 or 7376 or 7377 or 7685 or 7700 or 7704 or 7712 or 7906 or 8037 or 8157 => 1,
        8232 or 8761 or 8762 or 8763 or 9476 or 9477 or 9500 or 9501 or 9504 or 9547 => 1,
        9590 or 10089 or 11127 or 11128 or 11190 or 11208 or 11878 or 11990 or 12150 or 12372 => 1,
        14206 or 14345 or 14346 or 14347 or 14348 or 14349 or 14827 or 14928 or 14929 or 15266 => 1,
        17060 or 17062 or 17922 or 17924 or 18518 or 20389 or 22935 or 22942 or 23959 or 24892 => 1,
        25029 or 25030 or 25061 or 25063 or 25086 or 25171 or 25172 or 25198 or 27074 or 27081 => 1,
        27090 or 27116 or 27500 or 27564 or 28583 or 33354 or 33355 or 33357 or 34358 or 35487 => 1,
        35508 or 35822 or 35831 or 35840 or 35850 or 35929 or 36429 or 36433 or 36435 or 36438 => 1,
        36441 or 36445 or 36451 or 36469 or 36473 or 36474 or 36477 or 36488 or 36490 or 36497 => 1,
        36502 or 36507 or 36523 or 36525 or 36545 or 36568 or 36593 or 36600 or 36605 or 36677 => 1,
        36685 or 36686 or 36701 or 36707 or 36714 or 36719 or 36751 or 36754 or 36762 or 36767 => 1,
        36768 or 36770 or 36772 or 36774 or 36776 or 36780 or 36781 or 36782 or 36785 or 36788 => 1,
        36790 or 36792 or 36794 or 38363 or 38569 or 38622 or 40776 or 41755 or 42903 => 1,
        1281 or 1550 or 3531 or 3532 or 4645 or 4646 or 11546 or 11547 or 11548 or 11823 => 2,
        11824 or 11825 or 11826 or 12379 or 12616 or 24838 or 29632 or 36223 or 36434 or 36464 => 2,
        36479 or 36509 or 36541 or 36828 => 2,
        1482 => 4,
        1599 or 1642 or 1645 or 1677 or 8040 or 33865 => 3,
        _ => 0,
    };

    public static byte Secondary(int id) => id switch
    {
        11208 or 35487 or 36429 or 36595 or 36597 or 36620 or 36626 or 36637 or 36644 or 36728 => 5,
        36732 or 36735 => 5,
        26559 or 36543 or 36544 or 36549 or 36556 or 36565 or 36665 => 1,
        36573 => 2,
        _ => 0,
    };

    public static float Seam(int id) => id switch
    {
        31122 or 36549 or 36559 => 6.25f,
        36597 => 8.5f,
        _ => 0.0f,
    };

    public static string Caps(int id) => id switch
    {
        1089 or 25269 or 25271 or 25273 or 34821 or 36762 or 36768 or 36778 => "all",
        1271 or 1276 or 1281 or 2058 or 2134 or 2135 or 4645 or 4646 or 5359 or 7700 => "aboveBase",
        7906 or 13215 or 23959 or 25086 or 27528 or 27538 or 27539 or 34358 or 35475 or 35508 => "aboveBase",
        36469 or 36515 or 36780 or 36785 => "aboveBase",
        2255 or 5972 or 5973 or 11208 or 12548 or 14821 or 17922 or 17924 or 24745 or 24750 => "nonvertical",
        25105 or 25250 or 25256 or 25268 or 25270 or 25272 or 25274 or 25275 or 35929 or 35930 => "nonvertical",
        36431 or 36492 or 36536 or 36543 or 36544 or 36546 or 36548 or 36549 or 36556 or 36559 => "nonvertical",
        36563 or 36564 or 36565 or 36588 or 36590 or 36594 or 36595 or 36596 or 36597 or 36598 => "nonvertical",
        36600 or 36605 or 36607 or 36613 or 36621 or 36624 or 36625 or 36627 or 36632 or 36636 => "nonvertical",
        36637 or 36644 or 36647 or 36650 or 36654 or 36655 or 36658 or 36660 or 36661 or 36662 => "nonvertical",
        36664 or 36665 or 36680 or 36681 or 36685 or 36691 or 36692 or 36695 or 36698 or 36701 => "nonvertical",
        36707 or 36708 or 36709 or 36710 or 36711 or 36715 or 36716 or 36717 or 36728 or 36731 => "nonvertical",
        36735 or 36737 or 36738 or 36740 or 36741 or 36759 or 36760 or 36761 or 36764 or 36767 => "nonvertical",
        36774 or 36776 or 36777 or 36782 or 36784 or 36788 or 36790 or 36794 or 36796 or 36797 => "nonvertical",
        36799 or 38150 => "nonvertical",
        5356 or 5358 => "closedBottom",
        5361 or 20389 => "nonverticalAboveBase",
        9500 or 11547 or 11548 or 25106 or 35487 or 36429 or 36451 or 36561 or 36569 or 36570 => "bottom",
        36657 or 36678 or 36699 or 36712 or 36770 or 36772 or 36781 => "bottom",
        9547 or 11546 or 12372 or 14827 or 24520 or 36593 or 36771 => "raised",
        13220 or 35878 => "upper",
        25257 or 31122 => "thinSheet",
        27531 or 36456 or 36466 => "raisedTwo",
        _ => null,
    };

    public static float BaseHeight(int id) => id switch
    {
        36543 => 18f,
        36549 or 36559 => 16.25f,
        36605 => 21f,
        36764 => 16f,
        _ => 0.0f,
    };

    public static float Underside(int id) => id switch
    {
        5359 or 20389 or 25105 or 36536 or 36544 or 36548 or 36556 or 36563 or 36564 or 36588 => 12f,
        36590 or 36595 or 36627 or 36637 or 36654 or 36681 or 36685 or 36701 or 36707 or 36709 => 12f,
        36710 or 36717 or 36737 or 36738 or 36741 or 36778 or 36784 => 12f,
        36543 => 33f,
        36596 or 36597 or 36613 or 36621 or 36624 or 36625 => 17f,
        36605 => 20f,
        36715 => 24f,
        36760 or 36764 => 35f,
        36771 => 27f,
        _ => 0.0f,
    };

    public static float Lift(int id) => id switch
    {
        4646 => 1.25f,
        36461 or 36475 or 36483 => 0.35f,
        36742 => 0.5f,
        36743 => 0.65f,
        _ => 0.0f,
    };

    public static bool Contour(int id) => id switch
    {
        1181 or 36461 or 36475 or 36483 or 36527 or 36528 or 36536 or 36742 or 36743 => true,
        _ => false,
    };

    public static bool Skip(int id) => id switch
    {
        25109 or 36746 or 36748 or 36753 => true,
        _ => false,
    };

    public static bool Tint(int id,int texture) => id switch
    {
        1643 => texture is 57 or 59,
        36434 => texture is 90 or 91,
        36451 => texture is 63 or 64 or 73 or 90,
        36462 or 36792 or 36794 or 36796 or 36797 or 36799 => texture is 123,
        36464 => texture is 72 or 265,
        36479 => texture is 90 or 145 or 159 or 163 or 403,
        36489 => texture is 56,
        36490 => texture is 63 or 75 or 90,
        36712 => texture is 91,
        40625 => texture is 75,
        _ => false,
    };

    public static bool Smooth(int id,int texture) => id switch
    {
        36792 or 36794 or 36796 or 36797 or 36799 => texture is 123,
        _ => false,
    };

    public static bool Untextured(int id,int texture) => id switch
    {
        15265 or 15266 => texture is 225,
        _ => false,
    };

    public static bool Opaque(int id,int texture) => id switch
    {
        36492 => texture is 91,
        38150 => texture is 91 or 139 or 167,
        _ => false,
    };

    public static bool Separate(int id,int texture) => id switch
    {
        26559 => texture is 168 or 432,
        36464 => texture is 72,
        36543 or 36544 or 36549 or 36556 or 36565 or 36665 => texture is 63,
        36573 => texture is 90,
        36794 => texture is 123,
        _ => false,
    };

    public static float Opacity(int id) => id switch
    {
        2318 => 0.35f,
        _ => 1.0f,
    };

    public static bool TwoSided(int id,int texture) => id switch
    {
        1570 or 1637 or 8040 or 8157 => texture is 8,
        36462 => true,
        36543 => texture is 63,
        _ => false,
    };

    public static bool Solid(int id) => id switch
    {
        1491 or 11549 or 24521 or 36451 or 36477 or 36502 or 36744 => false,
        _ => true,
    };

    public static bool Passable(int id) => id switch
    {
        36719 or 36768 => true,
        _ => false,
    };

}
