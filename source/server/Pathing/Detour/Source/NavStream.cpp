#include "NavStream.hpp"
#include "DetourAlloc.h"
#include "DetourInterface.hpp"
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <unistd.h>
#if defined(__GLIBC__)
#	include <malloc.h>
#endif

namespace
{
	std::shared_mutex g_registryLock;
	std::unordered_map<const dtNavMesh*, std::unique_ptr<NavStream>> g_streams;

	struct SetHeader { int32_t magic, version, numTiles; dtNavMeshParams params; };
	struct TileHeader { dtTileRef ref; int32_t size; };

	int64_t NowSeconds()
	{
		return std::chrono::duration_cast<std::chrono::seconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
	}

	// Per-stream tile grid: the first tile at each (x, y) and a chain through the other layers at the same place.
	struct Grid
	{
		int minX = 0, minY = 0, w = 0, h = 0;
		std::vector<int> head, next;
	};
	std::unordered_map<const NavStream*, Grid> g_grids; // guarded by g_registryLock (written while holding it unique)

	const Grid* GridFor(const NavStream* s)
	{
		auto it = g_grids.find(s);
		return it == g_grids.end() ? nullptr : &it->second;
	}

	// Read the wanted tiles from the file WITHOUT any lock (pread on a descriptor kept open for the stream).
	struct Pending { int i; unsigned char* data; };
	void ReadTiles(NavStream* s, const std::vector<int>& want, std::vector<Pending>& out)
	{
		if (s->fd < 0) return;
		for (int i : want)
		{
			const NavStream::Tile& t = s->tiles[i];
			unsigned char* data = (unsigned char*)dtAlloc(t.size, DT_ALLOC_PERM);
			if (!data) break;
			if (pread(s->fd, data, t.size, t.offset) != (ssize_t)t.size)
			{
				dtFree(data);
				continue;
			}
			out.push_back({i, data});
		}
	}

	// Add the read tiles that are still missing (unique lock held by the caller); frees the ones another thread loaded first.
	void AddTiles(NavStream* s, std::vector<Pending>& pend)
	{
		for (Pending& p : pend)
		{
			const NavStream::Tile& t = s->tiles[p.i];
			if (s->loaded[p.i].load(std::memory_order_relaxed)) { dtFree(p.data); continue; }
			dtStatus st = s->mesh->addTile(p.data, t.size, DT_TILE_FREE_DATA, t.ref, nullptr);
			if (dtStatusFailed(st))
			{
				dtFree(p.data);
				continue;
			}
			s->loaded[p.i].store(true, std::memory_order_release);
			s->lastUsed[p.i].store(NowSeconds(), std::memory_order_relaxed);
			s->loadedCount.fetch_add(1);
			s->loadedBytes.fetch_add(t.size);
			s->loads.fetch_add(1);
		}
	}
}

NavStream* NavStreamFor(const dtNavMesh* mesh)
{
	if (!mesh) return nullptr;
	std::shared_lock<std::shared_mutex> l(g_registryLock);
	auto it = g_streams.find(mesh);
	return it == g_streams.end() ? nullptr : it->second.get();
}

NavStreamGuard::NavStreamGuard(const dtNavMesh* mesh, const float* bmin, const float* bmax, int padTiles)
{
	NavStream* s = NavStreamFor(mesh);
	if (!s) return;
	const Grid* g;
	{
		std::shared_lock<std::shared_mutex> l(g_registryLock);
		g = GridFor(s);
	}
	if (!g || g->w == 0) { return; }

	const dtNavMeshParams* p = mesh->getParams();
	auto tileX = [&](float x) { return (int)std::floor((x - p->orig[0]) / p->tileWidth); };
	auto tileY = [&](float z) { return (int)std::floor((z - p->orig[2]) / p->tileHeight); };
	int x0 = std::max(g->minX, tileX(std::min(bmin[0], bmax[0])) - padTiles);
	int x1 = std::min(g->minX + g->w - 1, tileX(std::max(bmin[0], bmax[0])) + padTiles);
	int y0 = std::max(g->minY, tileY(std::min(bmin[2], bmax[2])) - padTiles);
	int y1 = std::min(g->minY + g->h - 1, tileY(std::max(bmin[2], bmax[2])) + padTiles);

	s_ = s;
	std::vector<int> missing;
	const int64_t now = NowSeconds();
	for (;;)
	{
		s->lock.lock_shared();
		missing.clear();
		for (int y = y0; y <= y1; y++)
			for (int x = x0; x <= x1; x++)
				for (int i = g->head[(y - g->minY) * g->w + (x - g->minX)]; i >= 0; i = g->next[i])
				{
					s->lastUsed[i].store(now, std::memory_order_relaxed);
					if (!s->loaded[i].load(std::memory_order_acquire)) missing.push_back(i);
				}
		if (missing.empty()) return; // keeps the shared lock until the destructor
		s->lock.unlock_shared();
		std::vector<Pending> pend;
		ReadTiles(s, missing, pend);
		std::unique_lock<std::shared_mutex> u(s->lock);
		AddTiles(s, pend);
	}
}

NavStreamGuard::~NavStreamGuard()
{
	if (s_) s_->lock.unlock_shared();
}

DLLEXPORT bool LoadNavMeshStreaming(char const* file, dtNavMesh** const mesh)
{
	FILE* fp = std::fopen(file, "rb");
	if (!fp) return false;

	SetHeader header;
	if (std::fread(&header, sizeof(header), 1, fp) != 1 || header.magic != 0x4d534554 || header.version != 1)
	{
		std::fclose(fp);
		return false;
	}

	auto stream = std::make_unique<NavStream>();
	stream->path = file;
	for (int i = 0; i < header.numTiles; i++)
	{
		TileHeader th;
		if (std::fread(&th, sizeof(th), 1, fp) != 1 || th.ref == 0 || th.size == 0) break;
		long off = std::ftell(fp);
		dtMeshHeader mh;
		if (std::fread(&mh, sizeof(mh), 1, fp) != 1) break;
		stream->tiles.push_back({off, th.size, th.ref, mh.x, mh.y});
		std::fseek(fp, off + th.size, SEEK_SET);
	}
	std::fclose(fp);
	stream->fd = open(file, O_RDONLY | O_CLOEXEC);

	dtNavMesh* m = dtAllocNavMesh();
	if (dtStatusFailed(m->init(&header.params)))
	{
		dtFreeNavMesh(m);
		return false;
	}
	stream->mesh = m;

	const size_t n = stream->tiles.size();
	stream->loaded.reset(new std::atomic<bool>[n]);
	stream->lastUsed.reset(new std::atomic<int64_t>[n]);
	for (size_t i = 0; i < n; i++) { stream->loaded[i] = false; stream->lastUsed[i] = 0; }
	stream->pinned.assign(n, 0);

	Grid g;
	if (n > 0)
	{
		int maxX = stream->tiles[0].x, maxY = stream->tiles[0].y;
		g.minX = maxX; g.minY = maxY;
		for (auto& t : stream->tiles)
		{
			g.minX = std::min(g.minX, t.x); maxX = std::max(maxX, t.x);
			g.minY = std::min(g.minY, t.y); maxY = std::max(maxY, t.y);
		}
		g.w = maxX - g.minX + 1; g.h = maxY - g.minY + 1;
		g.head.assign((size_t)g.w * g.h, -1);
		g.next.assign(n, -1);
		for (size_t i = 0; i < n; i++)
		{
			size_t cell = (size_t)(stream->tiles[i].y - g.minY) * g.w + (stream->tiles[i].x - g.minX);
			g.next[i] = g.head[cell];
			g.head[cell] = (int)i;
		}
	}

	{
		std::unique_lock<std::shared_mutex> l(g_registryLock);
		g_grids[stream.get()] = std::move(g);
		g_streams[m] = std::move(stream);
	}
	*mesh = m;
	return true;
}

// Called from FreeNavMesh: forgets the stream (the managed side guarantees that no query is running on the mesh).
void NavStreamForget(const dtNavMesh* mesh)
{
	std::unique_lock<std::shared_mutex> l(g_registryLock);
	auto it = g_streams.find(mesh);
	if (it == g_streams.end()) return;
	g_grids.erase(it->second.get());
	g_streams.erase(it);
}

// Frees tiles unused for maxIdleSeconds, except pinned ones (door tiles). Returns how many were freed.
DLLEXPORT int SweepNavMeshTiles(dtNavMesh* mesh, int maxIdleSeconds)
{
	NavStream* s = NavStreamFor(mesh);
	if (!s) return 0;
	int freed = 0;
	{
	std::unique_lock<std::shared_mutex> u(s->lock);
	const int64_t now = NowSeconds();
	if (s->keepWhole.load()) return 0;
	for (size_t i = 0; i < s->tiles.size(); i++)
	{
		if (!s->loaded[i].load() || s->pinned[i]) continue;
		if (now - s->lastUsed[i].load(std::memory_order_relaxed) < maxIdleSeconds) continue;
		if (dtStatusFailed(mesh->removeTile(s->tiles[i].ref, nullptr, nullptr))) continue;
		s->loaded[i].store(false);
		s->loadedCount.fetch_sub(1);
		s->loadedBytes.fetch_sub(s->tiles[i].size);
		s->unloads.fetch_add(1);
		freed++;
	}
	}
#if defined(__GLIBC__)
	if (freed > 0) malloc_trim(0);
#endif
	return freed;
}

// Whole zone on or off. On reads every missing tile now, a few at a time so queries are not held up; off lets the
// sweep free them again once they are idle. Returns how many tiles were read. Call it off the game thread.
DLLEXPORT int SetNavMeshKeepWhole(dtNavMesh* mesh, bool keep)
{
	NavStream* s = NavStreamFor(mesh);
	if (!s) return 0;
	s->keepWhole.store(keep);
	if (!keep) return 0;
	const long before = s->loads.load();
	const size_t batch = 32;
	for (size_t from = 0; from < s->tiles.size(); from += batch)
	{
		std::vector<int> missing;
		for (size_t i = from; i < s->tiles.size() && i < from + batch; i++)
			if (!s->loaded[i].load(std::memory_order_acquire)) missing.push_back((int)i);
		if (missing.empty()) continue;
		std::vector<Pending> pend;
		ReadTiles(s, missing, pend);
		std::unique_lock<std::shared_mutex> u(s->lock);
		AddTiles(s, pend);
	}
	return (int)(s->loads.load() - before);
}

// Stats for logs and tests: out[0]=tiles in file, [1]=loaded, [2]=loaded bytes, [3]=loads so far, [4]=unloads so far. False if not streaming.
DLLEXPORT bool GetNavStreamStats(dtNavMesh* mesh, long long* out)
{
	NavStream* s = NavStreamFor(mesh);
	if (!s) return false;
	out[0] = (long long)s->tiles.size();
	out[1] = s->loadedCount.load();
	out[2] = s->loadedBytes.load();
	out[3] = s->loads.load();
	out[4] = s->unloads.load();
	return true;
}

// Keeps the tiles holding these polygons in memory (their runtime flags, door state, live only in the loaded tile).
void NavStreamPin(dtNavMesh* mesh, const dtPolyRef* refs, int count)
{
	NavStream* s = NavStreamFor(mesh);
	if (!s) return;
	const Grid* g;
	{
		std::shared_lock<std::shared_mutex> l(g_registryLock);
		g = GridFor(s);
	}
	if (!g) return;
	std::unique_lock<std::shared_mutex> u(s->lock);
	for (int k = 0; k < count; k++)
	{
		const dtMeshTile* tile = nullptr; const dtPoly* poly = nullptr;
		if (dtStatusFailed(mesh->getTileAndPolyByRef(refs[k], &tile, &poly)) || !tile) continue;
		int x = tile->header->x, y = tile->header->y, layer = tile->header->layer;
		if (x < g->minX || y < g->minY || x >= g->minX + g->w || y >= g->minY + g->h) continue;
		for (int i = g->head[(y - g->minY) * g->w + (x - g->minX)]; i >= 0; i = g->next[i])
		{
			(void)layer;
			s->pinned[i] = 1; // every layer at this place: a few extra tiles at most
		}
	}
}

NavStream::~NavStream()
{
	if (fd >= 0) ::close(fd);
}
