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

        [ServerProperty("pathfinding", "navmesh_tile_streaming", "Keep only the navmesh tiles that queries touch in memory (read from the zone's .nav file when needed, freed after navmesh_tile_idle_seconds unused) instead of whole zones. Cuts native memory by about three quarters. Takes effect at the next server start.", false)]
        public static bool NAVMESH_TILE_STREAMING;

        [ServerProperty("pathfinding", "navmesh_tile_idle_seconds", "With navmesh_tile_streaming on: seconds a tile may sit unused before it is freed (minimum 30).", 300)]
        public static int NAVMESH_TILE_IDLE_SECONDS;
    }
}
