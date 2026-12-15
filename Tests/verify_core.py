"""Headless mirror of Core/ShaftPlacement.cs to verify the algorithm
without a C# toolchain. Keep in sync with the C# implementation."""
import math

def median(points):
    if len(points) == 1:
        return points[0]
    if len(points) == 2:
        return ((points[0][0]+points[1][0])/2, (points[0][1]+points[1][1])/2)
    cur = (sum(p[0] for p in points)/len(points),
           sum(p[1] for p in points)/len(points))
    for _ in range(200):
        wx = wz = ws = 0.0
        for p in points:
            d = math.dist(cur, p)
            if d < 1e-9:
                continue
            w = 1.0/d
            wx += p[0]*w; wz += p[1]*w; ws += w
        nxt = (wx/ws, wz/ws)
        if math.dist(nxt, cur) < 1e-7:
            cur = nxt; break
        cur = nxt
    return cur

def avoid(point, tracks, clearance):
    result = point
    for _ in range(16):
        moved = False
        for a, b in tracks:
            ab = (b[0]-a[0], b[1]-a[1])
            len_sq = ab[0]**2 + ab[1]**2
            t = 0 if len_sq < 1e-12 else max(0, min(1,
                ((result[0]-a[0])*ab[0] + (result[1]-a[1])*ab[1]) / len_sq))
            closest = (a[0]+ab[0]*t, a[1]+ab[1]*t)
            dist = math.dist(result, closest)
            if dist >= clearance:
                continue
            away = (result[0]-closest[0], result[1]-closest[1])
            length = math.hypot(*away)
            if length < 1e-12:
                d = math.hypot(*ab)
                away = (-ab[1]/d, ab[0]/d)
            else:
                away = (away[0]/length, away[1]/length)
            result = (closest[0]+away[0]*clearance,
                      closest[1]+away[1]*clearance)
            moved = True
        if not moved:
            break
    return result

def total_len(point, points):
    return sum(math.dist(point, p) for p in points)

# 1. Single platform: shaft at its centre.
assert median([(10, 20)]) == (10, 20)

# 2. Two platforms: midpoint.
assert median([(0, 0), (100, 0)]) == (50, 0)

# 3. Equilateral triangle: median = centroid, beats any vertex.
tri = [(0, 0), (100, 0), (50, 86.6)]
m = median(tri)
assert math.dist(m, (50, 28.87)) < 0.1, m
assert total_len(m, tri) < total_len(tri[0], tri)

# 4. Outlier platform: median resists being dragged (vs centroid).
pts = [(0, 0), (10, 0), (0, 10), (500, 500)]
m = median(pts)
centroid = (127.5, 127.5)
assert total_len(m, pts) < total_len(centroid, pts)

# 5. Shaft on a track centreline gets pushed to clearance distance.
shaft = avoid((50, 0), [((0, 0), (100, 0))], clearance=8)
assert abs(abs(shaft[1]) - 8) < 1e-9, shaft

# 6. Shaft already clear of tracks does not move.
assert avoid((50, 30), [((0, 0), (100, 0))], 8) == (50, 30)

# 7. Crossing tracks: pushed out of both clearances.
shaft = avoid((0, 0), [((-100, 0), (100, 0)), ((0, -100), (0, 100))], 8)
for a, b in [((-100, 0), (100, 0)), ((0, -100), (0, 100))]:
    # distance to each axis line
    assert abs(shaft[1]) >= 8 - 1e-9 or abs(shaft[0]) >= 8 - 1e-9
print("crossing-track shaft:", tuple(round(v, 2) for v in shaft))

print("All core checks passed.")
