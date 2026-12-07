// DCS (theater) <-> WGS84 via the same transverse Mercator as DCS (Geo.cs, 1:1 port).
// Plain script: toLL/toXZ are globals for app.js. m = { Lon0, FE, FN } (TM parameters, from /api/static).
// DCS: x = north meters, z = east meters. Tile/image positioning is done by MapLibre (app.js).
const A = 6378137, F = 1 / 298.257223563, K0 = 0.9996, D2R = Math.PI / 180, R2D = 180 / Math.PI;
const E2 = F * (2 - F), Ep2 = E2 / (1 - E2);

function toLL(x, z, m) {
  const e1 = (1 - Math.sqrt(1 - E2)) / (1 + Math.sqrt(1 - E2));
  const mm = (x - m.FN) / K0, mu = mm / (A * (1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 ** 3 / 256));
  const p1 = mu + (3 * e1 / 2 - 27 * e1 ** 3 / 32) * Math.sin(2 * mu) + (21 * e1 * e1 / 16 - 55 * e1 ** 4 / 32) * Math.sin(4 * mu)
    + 151 * e1 ** 3 / 96 * Math.sin(6 * mu) + 1097 * e1 ** 4 / 512 * Math.sin(8 * mu);
  const s = Math.sin(p1), c = Math.cos(p1), t = Math.tan(p1);
  const C1 = Ep2 * c * c, T1 = t * t, n1 = A / Math.sqrt(1 - E2 * s * s), r1 = A * (1 - E2) / (1 - E2 * s * s) ** 1.5;
  const d = (z - m.FE) / (n1 * K0);
  const lat = p1 - n1 * t / r1 * (d * d / 2 - (5 + 3 * T1 + 10 * C1 - 4 * C1 * C1 - 9 * Ep2) * d ** 4 / 24
    + (61 + 90 * T1 + 298 * C1 + 45 * T1 * T1 - 252 * Ep2 - 3 * C1 * C1) * d ** 6 / 720);
  const lon = (d - (1 + 2 * T1 + C1) * d ** 3 / 6 + (5 - 2 * C1 + 28 * T1 - 3 * C1 * C1 + 8 * Ep2 + 24 * T1 * T1) * d ** 5 / 120) / c;
  return [lat * R2D, m.Lon0 + lon * R2D];
}

function toXZ(lat, lon, m) {
  const phi = lat * D2R, lam = (lon - m.Lon0) * D2R;
  const s = Math.sin(phi), c = Math.cos(phi), t = Math.tan(phi);
  const n = A / Math.sqrt(1 - E2 * s * s), T = t * t, C = Ep2 * c * c, a = lam * c;
  const M = A * ((1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 ** 3 / 256) * phi
    - (3 * E2 / 8 + 3 * E2 * E2 / 32 + 45 * E2 ** 3 / 1024) * Math.sin(2 * phi)
    + (15 * E2 * E2 / 256 + 45 * E2 ** 3 / 1024) * Math.sin(4 * phi)
    - 35 * E2 ** 3 / 3072 * Math.sin(6 * phi));
  return [m.FN + K0 * (M + n * t * (a * a / 2 + (5 - T + 9 * C + 4 * C * C) * a ** 4 / 24
    + (61 - 58 * T + T * T + 600 * C - 330 * Ep2) * a ** 6 / 720)),
  m.FE + K0 * n * (a + (1 - T + C) * a ** 3 / 6 + (5 - 18 * T + T * T + 72 * C - 58 * Ep2) * a ** 5 / 120)];
}
