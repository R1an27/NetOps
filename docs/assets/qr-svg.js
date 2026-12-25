// === [CK12] Offline ISO/IEC 18004 QR Code SVG Generator (Byte mode, ECC Level M, Versions 1-6) ===
// Zero external dependencies or API calls. Emits 1 background <rect> and 1 merged <path>
// using CSS tokens (var(--color-ink) light plate, var(--color-paper) dark modules).

(function (global) {
  "use strict";

  // Version specs for Error Correction Level M (00)
  // [version, size, totalDataBytes, ecBytesPerBlock, blockCount, alignmentCenters]
  var VERSIONS = [
    null,
    [1, 21, 16, 10, 1, []],
    [2, 25, 28, 16, 1, [6, 18]],
    [3, 29, 44, 26, 1, [6, 22]],
    [4, 33, 64, 18, 2, [6, 26]],
    [5, 37, 86, 24, 2, [6, 30]],
    [6, 41, 108, 16, 4, [6, 34]]
  ];

  // GF(256) with primitive polynomial 0x11d
  var EXP = new Uint8Array(512);
  var LOG = new Uint8Array(256);
  (function initGf() {
    var x = 1;
    for (var i = 0; i < 255; i++) {
      EXP[i] = x;
      LOG[x] = i;
      x <<= 1;
      if (x & 0x100) x ^= 0x11d;
    }
    for (var j = 255; j < 512; j++) EXP[j] = EXP[j - 255];
  })();

  function gfMul(a, b) {
    if (a === 0 || b === 0) return 0;
    return EXP[LOG[a] + LOG[b]];
  }

  function polyMul(p, q) {
    var out = new Uint8Array(p.length + q.length - 1);
    for (var i = 0; i < p.length; i++) {
      for (var j = 0; j < q.length; j++) {
        out[i + j] ^= gfMul(p[i], q[j]);
      }
    }
    return out;
  }

  function rsGenerator(degree) {
    var g = new Uint8Array([1]);
    for (var i = 0; i < degree; i++) {
      g = polyMul(g, new Uint8Array([1, EXP[i]]));
    }
    return g;
  }

  function rsEncode(data, ecCount) {
    var gen = rsGenerator(ecCount);
    var res = new Uint8Array(data.length + ecCount);
    res.set(data, 0);
    for (var i = 0; i < data.length; i++) {
      var coef = res[i];
      if (coef !== 0) {
        for (var j = 0; j < gen.length; j++) {
          res[i + j] ^= gfMul(gen[j], coef);
        }
      }
    }
    return res.slice(data.length);
  }

  function toUtf8Bytes(str) {
    if (typeof TextEncoder !== "undefined") {
      return Array.from(new TextEncoder().encode(str));
    }
    var bytes = [];
    for (var i = 0; i < str.length; i++) {
      var c = str.charCodeAt(i);
      if (c < 0x80) bytes.push(c);
      else if (c < 0x800) {
        bytes.push(0xc0 | (c >> 6), 0x80 | (c & 0x3f));
      } else {
        bytes.push(0xe0 | (c >> 12), 0x80 | ((c >> 6) & 0x3f), 0x80 | (c & 0x3f));
      }
    }
    return bytes;
  }

  function selectVersion(byteLen) {
    for (var v = 1; v < VERSIONS.length; v++) {
      // 4-bit mode + 8-bit char count (versions 1-9) = 12 bits overhead
      var capacity = VERSIONS[v][2] - 2;
      if (byteLen <= capacity) return VERSIONS[v];
    }
    throw new Error("QR input exceeds Version 6-M capacity (" + byteLen + " bytes)");
  }

  function buildCodewords(bytes, spec) {
    var totalData = spec[2];
    var ecLen = spec[3];
    var blocks = spec[4];
    var bits = [];

    function pushBits(val, len) {
      for (var i = len - 1; i >= 0; i--) {
        bits.push((val >> i) & 1);
      }
    }

    // Mode 0100 (Byte), 8-bit length, payload
    pushBits(0x4, 4);
    pushBits(bytes.length, 8);
    for (var i = 0; i < bytes.length; i++) pushBits(bytes[i], 8);

    // Terminator up to 4 zero bits
    var maxBits = totalData * 8;
    var term = Math.min(4, maxBits - bits.length);
    for (var t = 0; t < term; t++) bits.push(0);

    // Align to byte boundary
    while (bits.length % 8 !== 0) bits.push(0);

    var data = new Uint8Array(totalData);
    var idx = 0;
    for (var b = 0; b < bits.length; b += 8) {
      var byte = 0;
      for (var k = 0; k < 8; k++) byte = (byte << 1) | bits[b + k];
      data[idx++] = byte;
    }

    // Alternating pad bytes
    var pads = [0xec, 0x11];
    var p = 0;
    while (idx < totalData) {
      data[idx++] = pads[p & 1];
      p++;
    }

    // Split into equal blocks (true for V1-M..V6-M) and compute RS EC
    var blockSize = totalData / blocks;
    var dataBlocks = [];
    var ecBlocks = [];
    for (var bl = 0; bl < blocks; bl++) {
      var slice = data.slice(bl * blockSize, (bl + 1) * blockSize);
      dataBlocks.push(slice);
      ecBlocks.push(rsEncode(slice, ecLen));
    }

    // Interleave data codewords, then EC codewords
    var out = [];
    for (var d = 0; d < blockSize; d++) {
      for (var db = 0; db < blocks; db++) out.push(dataBlocks[db][d]);
    }
    for (var e = 0; e < ecLen; e++) {
      for (var eb = 0; eb < blocks; eb++) out.push(ecBlocks[eb][e]);
    }
    return out;
  }

  function makeGrid(size, fill) {
    var g = new Array(size);
    for (var r = 0; r < size; r++) {
      g[r] = new Array(size);
      for (var c = 0; c < size; c++) g[r][c] = fill;
    }
    return g;
  }

  function setModule(grid, isFunc, r, c, val) {
    if (r < 0 || c < 0 || r >= grid.length || c >= grid.length) return;
    grid[r][c] = val ? 1 : 0;
    isFunc[r][c] = true;
  }

  function drawFinder(grid, isFunc, top, left) {
    for (var r = -1; r <= 7; r++) {
      for (var c = -1; c <= 7; c++) {
        var inOuter = r >= 0 && r <= 6 && c >= 0 && c <= 6;
        var dark =
          inOuter &&
          (r === 0 || r === 6 || c === 0 || c === 6 || (r >= 2 && r <= 4 && c >= 2 && c <= 4));
        setModule(grid, isFunc, top + r, left + c, dark);
      }
    }
  }

  function drawAlignment(grid, isFunc, cr, cc) {
    for (var r = -2; r <= 2; r++) {
      for (var c = -2; c <= 2; c++) {
        var dark = Math.max(Math.abs(r), Math.abs(c)) !== 1;
        setModule(grid, isFunc, cr + r, cc + c, dark);
      }
    }
  }

  function bchFormatBits(mask) {
    // EC Level M = 00
    var data = mask & 0x7;
    var rem = data << 10;
    var gen = 0x537;
    for (var i = 4; i >= 0; i--) {
      if ((rem >> (i + 10)) & 1) {
        rem ^= gen << i;
      }
    }
    return ((data << 10) | rem) ^ 0x5412;
  }

  function writeFormatBits(grid, isFunc, mask) {
    var n = grid.length;
    var bits = bchFormatBits(mask);
    // Bit 14 (MSB) to bit 0 (LSB)
    for (var i = 0; i < 15; i++) {
      var bit = (bits >> (14 - i)) & 1;
      // Copy 1: around top-left finder
      if (i < 6) setModule(grid, isFunc, 8, i, bit);
      else if (i === 6) setModule(grid, isFunc, 8, 7, bit);
      else if (i === 7) setModule(grid, isFunc, 8, 8, bit);
      else if (i === 8) setModule(grid, isFunc, 7, 8, bit);
      else setModule(grid, isFunc, 14 - i, 8, bit);

      // Copy 2: bottom-left (col 8 going up) & top-right (row 8 going right)
      if (i < 7) setModule(grid, isFunc, n - 1 - i, 8, bit);
      else setModule(grid, isFunc, 8, n - 15 + i, bit);
    }
  }

  function maskMatch(mask, r, c) {
    switch (mask) {
      case 0: return (r + c) % 2 === 0;
      case 1: return r % 2 === 0;
      case 2: return c % 3 === 0;
      case 3: return (r + c) % 3 === 0;
      case 4: return (Math.floor(r / 2) + Math.floor(c / 3)) % 2 === 0;
      case 5: return ((r * c) % 2) + ((r * c) % 3) === 0;
      case 6: return (((r * c) % 2) + ((r * c) % 3)) % 2 === 0;
      case 7: return (((r + c) % 2) + ((r * c) % 3)) % 2 === 0;
      default: return false;
    }
  }

  function placeData(grid, isFunc, codewords) {
    var n = grid.length;
    var totalBits = codewords.length * 8;
    var bitIdx = 0;
    var up = true;

    for (var col = n - 1; col >= 1; col -= 2) {
      if (col === 6) col--;
      for (var step = 0; step < n; step++) {
        var row = up ? n - 1 - step : step;
        for (var dx = 0; dx < 2; dx++) {
          var c = col - dx;
          if (!isFunc[row][c]) {
            var val = 0;
            if (bitIdx < totalBits) {
              val = (codewords[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1;
              bitIdx++;
            }
            grid[row][c] = val;
          }
        }
      }
      up = !up;
    }
  }

  function cloneGrid(g) {
    return g.map(function (row) { return row.slice(); });
  }

  function calcPenalty(g) {
    var n = g.length;
    var penalty = 0;

    // Rule 1: 5+ consecutive same-colored modules in row/col
    function scanRuns(isRow) {
      for (var i = 0; i < n; i++) {
        var runVal = isRow ? g[i][0] : g[0][i];
        var runLen = 1;
        for (var j = 1; j < n; j++) {
          var v = isRow ? g[i][j] : g[j][i];
          if (v === runVal) {
            runLen++;
          } else {
            if (runLen >= 5) penalty += 3 + (runLen - 5);
            runVal = v;
            runLen = 1;
          }
        }
        if (runLen >= 5) penalty += 3 + (runLen - 5);
      }
    }
    scanRuns(true);
    scanRuns(false);

    // Rule 2: 2x2 blocks of same color
    for (var r = 0; r < n - 1; r++) {
      for (var c = 0; c < n - 1; c++) {
        var v = g[r][c];
        if (v === g[r][c + 1] && v === g[r + 1][c] && v === g[r + 1][c + 1]) {
          penalty += 3;
        }
      }
    }

    // Rule 3: Finder-like 1:1:3:1:1 patterns preceded/followed by 4 light modules
    var patA = [1, 0, 1, 1, 1, 0, 1, 0, 0, 0, 0];
    var patB = [0, 0, 0, 0, 1, 0, 1, 1, 1, 0, 1];
    function matchPat(arr, start, pat) {
      for (var k = 0; k < 11; k++) {
        if (arr[start + k] !== pat[k]) return false;
      }
      return true;
    }
    for (var ri = 0; ri < n; ri++) {
      var row = g[ri];
      for (var rc = 0; rc <= n - 11; rc++) {
        if (matchPat(row, rc, patA) || matchPat(row, rc, patB)) penalty += 40;
      }
    }
    var colArr = new Array(n);
    for (var ci = 0; ci < n; ci++) {
      for (var cr = 0; cr < n; cr++) colArr[cr] = g[cr][ci];
      for (var cc = 0; cc <= n - 11; cc++) {
        if (matchPat(colArr, cc, patA) || matchPat(colArr, cc, patB)) penalty += 40;
      }
    }

    // Rule 4: Dark ratio deviation from 50%
    var dark = 0;
    for (var rr = 0; rr < n; rr++) {
      for (var ccc = 0; ccc < n; ccc++) {
        if (g[rr][ccc]) dark++;
      }
    }
    var pct = (dark * 100) / (n * n);
    var prev5 = Math.floor(pct / 5) * 5;
    var next5 = prev5 + 5;
    penalty += Math.min(Math.abs(prev5 - 50), Math.abs(next5 - 50)) * 2;

    return penalty;
  }

  function encodeMatrix(text) {
    var bytes = toUtf8Bytes(String(text));
    var spec = selectVersion(bytes.length);
    var version = spec[0];
    var size = spec[1];
    var align = spec[5];

    var grid = makeGrid(size, 0);
    var isFunc = makeGrid(size, false);

    drawFinder(grid, isFunc, 0, 0);
    drawFinder(grid, isFunc, 0, size - 7);
    drawFinder(grid, isFunc, size - 7, 0);

    // Timing patterns
    for (var i = 8; i < size - 8; i++) {
      setModule(grid, isFunc, 6, i, i % 2 === 0);
      setModule(grid, isFunc, i, 6, i % 2 === 0);
    }

    // Alignment patterns (skipping finder corners)
    for (var ai = 0; ai < align.length; ai++) {
      for (var aj = 0; aj < align.length; aj++) {
        var ar = align[ai];
        var ac = align[aj];
        if ((ai === 0 && aj === 0) || (ai === 0 && aj === align.length - 1) || (ai === align.length - 1 && aj === 0)) {
          continue;
        }
        drawAlignment(grid, isFunc, ar, ac);
      }
    }

    // Reserve format info strips & place fixed dark module
    writeFormatBits(grid, isFunc, 0);
    setModule(grid, isFunc, 4 * version + 9, 8, 1);

    // Place data + RS EC codewords
    var codewords = buildCodewords(bytes, spec);
    placeData(grid, isFunc, codewords);

    // Evaluate all 8 masks and pick the lowest penalty
    var bestMask = 0;
    var bestScore = Infinity;
    var bestGrid = null;
    for (var m = 0; m < 8; m++) {
      var cand = cloneGrid(grid);
      for (var r = 0; r < size; r++) {
        for (var c = 0; c < size; c++) {
          if (!isFunc[r][c] && maskMatch(m, r, c)) {
            cand[r][c] ^= 1;
          }
        }
      }
      writeFormatBits(cand, isFunc, m);
      var score = calcPenalty(cand);
      if (score < bestScore) {
        bestScore = score;
        bestMask = m;
        bestGrid = cand;
      }
    }

    return {
      version: version,
      size: size,
      mask: bestMask,
      formatBits: bchFormatBits(bestMask),
      modules: bestGrid
    };
  }

  function escapeAttr(str) {
    return String(str)
      .replace(/&/g, "&amp;")
      .replace(/"/g, "&quot;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;");
  }

  function renderSvg(text, opts) {
    var options = opts || {};
    var margin = typeof options.margin === "number" ? options.margin : 4;
    var px = typeof options.size === "number" ? options.size : 208;
    var label = options.label || "Mã QR tải NetOps v2";
    var cls = options.className || "qr-diagram-svg";

    var encoded = encodeMatrix(text);
    var n = encoded.size;
    var total = n + margin * 2;
    var paths = [];

    for (var r = 0; r < n; r++) {
      var row = encoded.modules[r];
      var c = 0;
      while (c < n) {
        if (row[c]) {
          var start = c;
          while (c < n && row[c]) c++;
          paths.push("M" + (start + margin) + " " + (r + margin) + "h" + (c - start) + "v1h-" + (c - start) + "z");
        } else {
          c++;
        }
      }
    }

    return (
      '<svg class="' + escapeAttr(cls) + '"' +
      ' role="img"' +
      ' aria-label="' + escapeAttr(label) + '"' +
      ' width="' + px + '"' +
      ' height="' + px + '"' +
      ' viewBox="0 0 ' + total + ' ' + total + '"' +
      ' shape-rendering="crispEdges"' +
      ' xmlns="http://www.w3.org/2000/svg">' +
      '<rect width="' + total + '" height="' + total + '" fill="var(--color-ink)" />' +
      '<path d="' + paths.join("") + '" fill="var(--color-paper)" />' +
      '</svg>'
    );
  }

  global.NetOpsQr = {
    encodeMatrix: encodeMatrix,
    renderSvg: renderSvg,
    _bchFormatBits: bchFormatBits
  };
})(typeof window !== "undefined" ? window : globalThis);
