using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>Navmesh memory settings. Defaults keep the stock behaviour: every zone's mesh is read at startup.</summary>
    public static class NavmeshProperties
    {
        [ServerProperty("pathfinding", "navmesh_lazy_load", "Load a zone's navmesh on its first path query instead of all at startup, and free it after navmesh_idle_unload_minutes without use. Saves several GB of native memory. Takes effect at the next server start.", false)]
        public static bool NAVMESH_LAZY_LOAD;

        [ServerProperty("pathfinding", "navmesh_idle_unload_minutes", "With navmesh_lazy_load on: minutes a zone's navmesh may sit unused before it is freed (minimum 1).", 10)]
        public static int NAVMESH_IDLE_UNLOAD_MINUTES;

        [ServerProperty("pathfinding", "navmesh_tile_streaming", "Keep only the navmesh tiles that queries touch in memory (read from the zone's .nav file when needed, freed after navmesh_tile_idle_seconds unused) instead of whole zones. Cuts native memory by about three quarters. Takes effect at the next server start.", true)]
        public static bool NAVMESH_TILE_STREAMING;

        [ServerProperty("pathfinding", "navmesh_tile_idle_seconds", "With navmesh_tile_streaming on: seconds a tile may sit unused before it is freed (minimum 30).", 300)]
        public static int NAVMESH_TILE_IDLE_SECONDS;

        [ServerProperty("pathfinding", "navmesh_whole_zones_near_players", "With navmesh_tile_streaming on: a zone with a player in it or near its border is kept whole in memory, so route searches there never wait for tiles. Other zones keep loading tiles as needed.", true)]
        public static bool NAVMESH_WHOLE_ZONES_NEAR_PLAYERS;

        [ServerProperty("pathfinding", "navmesh_bot_search_nodes", "Most navmesh nodes one path search of a bot may open before it gives up with a partial path (0 = no limit, at most 16384).", 0)]
        public static int NAVMESH_BOT_SEARCH_NODES;

        [ServerProperty("pathfinding", "navmesh_bot_search_pad", "With navmesh_tile_streaming on: how many tiles around a bot's search may be loaded when the first try finds no full path (tried: 2, 8, 32). 0 = no limit.", 8)]
        public static int NAVMESH_BOT_SEARCH_PAD;

        [ServerProperty("pathfinding", "navmesh_bot_long_search_distance", "In a zone with a travel network, a bot's path search between points at least this far apart (game units) is refused unless it walks one stretch of that network: long walks follow the network. 0 = never refuse.", 6000)]
        public static int NAVMESH_BOT_LONG_SEARCH;
    }
}
