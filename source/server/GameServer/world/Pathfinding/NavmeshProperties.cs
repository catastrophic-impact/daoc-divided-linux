using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Navmesh settings. Only the tiles that queries touch are kept in memory; zones near players are kept whole.</summary>
    public static class NavmeshProperties
    {
        [ServerProperty("pathfinding", "navmesh_tile_idle_seconds", "Seconds a tile may sit unused before it is freed (minimum 30).", 300)]
        public static int NAVMESH_TILE_IDLE_SECONDS;

        [ServerProperty("pathfinding", "navmesh_bot_search_nodes", "Most navmesh nodes one path search of a bot may open before it gives up with a partial path (0 = no limit, at most 16384).", 0)]
        public static int NAVMESH_BOT_SEARCH_NODES;

        [ServerProperty("pathfinding", "navmesh_bot_search_pad", "How many tiles around a bot's search may be loaded when the first try finds no full path (tried: 2, 8, 32). 0 = no limit.", 8)]
        public static int NAVMESH_BOT_SEARCH_PAD;

        [ServerProperty("pathfinding", "navmesh_bot_long_search_distance", "In a zone with a travel network, a bot's path search between points at least this far apart (game units) is refused unless it walks one stretch of that network: long walks follow the network. 0 = never refuse.", 6000)]
        public static int NAVMESH_BOT_LONG_SEARCH;
    }
}
