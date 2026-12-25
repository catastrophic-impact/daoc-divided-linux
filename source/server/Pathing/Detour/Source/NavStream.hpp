// Tile streaming for Detour navmeshes: a mesh opened with LoadNavMeshStreaming holds only an index of its tiles;
// the tiles a query needs are read from the .nav file just before it runs, and tiles idle for a while are freed.
// Meshes opened with LoadNavMesh are not touched by any of this (the lookups find no stream and do nothing).
#pragma once
#include "DetourNavMesh.h"
#include "DetourNavMeshQuery.h"
#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>
#include <shared_mutex>
#include <string>
#include <unordered_map>
#include <vector>

struct NavStream
{
	struct Tile { long offset; int size; dtTileRef ref; int x, y; };

	std::string path;
	std::vector<Tile> tiles;
	std::unordered_map<uint64_t, std::vector<int>> byXY;
	std::unique_ptr<std::atomic<bool>[]> loaded;
	std::unique_ptr<std::atomic<int64_t>[]> lastUsed; // seconds, steady clock
	std::vector<char> pinned;                          // guarded by lock (unique)
	std::shared_mutex lock;                            // shared: a query is running; unique: tiles are added or removed
	std::atomic<long> loadedCount{0};
	std::atomic<long> loadedBytes{0};
	std::atomic<long> loads{0}, unloads{0};
	std::atomic<bool> keepWhole{false};                // the sweep leaves every tile (a player is in the zone)
	dtNavMesh* mesh = nullptr;
	int fd = -1; // read-only descriptor for pread, closed with the stream
	NavStream() = default;
	NavStream(const NavStream&) = delete;
	~NavStream();
};

NavStream* NavStreamFor(const dtNavMesh* mesh);
void NavStreamForget(const dtNavMesh* mesh);
void NavStreamPin(dtNavMesh* mesh, const dtPolyRef* refs, int count);

// Holds the stream's shared lock for the duration of one query, after making sure the tiles of a box are loaded.
class NavStreamGuard
{
public:
	// box in Detour coordinates (x, y up, z); padTiles extra tiles on every side. mesh may be null or not streaming.
	NavStreamGuard(const dtNavMesh* mesh, const float* bmin, const float* bmax, int padTiles);
	~NavStreamGuard();
	NavStreamGuard(const NavStreamGuard&) = delete;
	NavStreamGuard& operator=(const NavStreamGuard&) = delete;
	NavStream* stream() const { return s_; }
private:
	NavStream* s_ = nullptr;
};
