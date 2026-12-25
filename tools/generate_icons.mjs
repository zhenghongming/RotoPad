#!/usr/bin/env node
/**
 * Generate RotoPad application icons (C5: Warm Titanium Obsidian Wheel)
 * 48px 以上使用完整 3D 版；16/24/32px 使用独立绘制的光学简化版。
 * Outputs:
 *   - src/RotoPad.App/Resources/icon.svg
 *   - src/RotoPad.App/Resources/icon.ico  (16 / 24 / 32 / 48 / 64 / 128 / 256 px)
 */
import fs from "node:fs";
import path from "node:path";
import os from "node:os";
import zlib from "node:zlib";
import { execFileSync } from "node:child_process";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "..");
const resDir = path.join(repoRoot, "src", "RotoPad.App", "Resources");
const svgOut = path.join(resDir, "icon.svg");
const icoOut = path.join(resDir, "icon.ico");

// C5: Warm Titanium Obsidian 6-Sector 3D Radial Wheel
function buildC5Svg() {
  const cx = 128, cy = 128, sy = 0.85;
  const f = n => Number(n.toFixed(2));
  const pt = (r, deg, dy = 0) => {
    const a = (deg - 90) * Math.PI / 180;
    return [f(cx + r * Math.cos(a)), f(cy + r * Math.sin(a) * sy + dy)];
  };
  const sectorPath = (rIn, rOut, a0, a1) => {
    const [x1, y1] = pt(rOut, a0);
    const [x2, y2] = pt(rOut, a1);
    const [x3, y3] = pt(rIn, a1);
    const [x4, y4] = pt(rIn, a0);
    return `M${x1} ${y1} A${rOut} ${f(rOut * sy)} 0 0 1 ${x2} ${y2} L${x3} ${y3} A${rIn} ${f(rIn * sy)} 0 0 0 ${x4} ${y4} Z`;
  };
  const skirt = (r, depth) => {
    const [x1, y1] = pt(r, 90, 0);
    const [x2, y2] = pt(r, 270, 0);
    const [x2b, y2b] = pt(r, 270, depth);
    const [x1b, y1b] = pt(r, 90, depth);
    return `M${x1} ${y1} A${r} ${f(r * sy)} 0 0 1 ${x2} ${y2} L${x2b} ${y2b} A${r} ${f(r * sy)} 0 0 0 ${x1b} ${y1b} Z`;
  };

  const secs = [];
  for (let i = 0; i < 6; i++) {
    // 加粗扇区间隙，保证 48px 仍能清楚分出六段，不靠细描边撑轮廓。
    const a0 = i * 60 - 30 + 4.2;
    const a1 = i * 60 + 30 - 4.2;
    const d = sectorPath(30, 74, a0, a1);
    if (i === 0) {
      secs.push(`    <path d="${d}" fill="url(#gold)" stroke="#FFF4D6" stroke-opacity="0.75" stroke-width="1.3"/>`);
    } else if (i === 1) {
      secs.push(`    <path d="${d}" fill="url(#amber2)" stroke="#FFDCA5" stroke-opacity="0.45" stroke-width="1.1"/>`);
    } else {
      secs.push(`    <path d="${d}" fill="url(#darksec)" stroke="#FFF5E6" stroke-opacity="0.22" stroke-width="1"/>`);
    }
  }

  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256">
  <defs>
    <linearGradient id="ti" x1="0.1" y1="0" x2="0.9" y2="1">
      <stop offset="0%" stop-color="#F2ECE2"/>
      <stop offset="45%" stop-color="#D7CFC2"/>
      <stop offset="100%" stop-color="#9E9486"/>
    </linearGradient>
    <linearGradient id="skirt" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0%" stop-color="#423C34"/>
      <stop offset="100%" stop-color="#1E1B18"/>
    </linearGradient>
    <linearGradient id="darksec" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#3E454E"/>
      <stop offset="100%" stop-color="#23272D"/>
    </linearGradient>
    <linearGradient id="gold" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#FFD16E"/>
      <stop offset="55%" stop-color="#F5A028"/>
      <stop offset="100%" stop-color="#D96B1F"/>
    </linearGradient>
    <linearGradient id="amber2" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#F5B952"/>
      <stop offset="100%" stop-color="#A65E1B"/>
    </linearGradient>
  </defs>
  <rect x="12" y="12" width="232" height="232" rx="54" fill="url(#ti)"/>
  <rect x="14" y="14" width="228" height="228" rx="52" fill="none" stroke="#FFFFFF" stroke-opacity="0.55" stroke-width="2"/>
  <rect x="12" y="12" width="232" height="232" rx="54" fill="none" stroke="#2D2A26" stroke-opacity="0.45" stroke-width="3"/>
  <path d="${skirt(83, 15)}" fill="url(#skirt)"/>
  <ellipse cx="128" cy="128" rx="83" ry="${f(83 * sy)}" fill="#1C1F24" stroke="#FFFFFF" stroke-opacity="0.22" stroke-width="1.5"/>
${secs.join("\n")}
  <ellipse cx="128" cy="128" rx="26" ry="${f(26 * sy)}" fill="url(#ti)" stroke="#1A1D21" stroke-width="2.2"/>
  <ellipse cx="128" cy="128" rx="9.5" ry="${f(9.5 * sy)}" fill="#F5A028"/>
</svg>
`;
}

/**
 * 小尺寸（16/24/32px）专用光学版：去掉透视细节和细描边，改用正面六分环 + 粗间隙 +
 * 更大的中心 hub。轮廓与高亮关系仍与主图标一致（顶部两枚暖色扇区）。
 */
function buildCompactSvg() {
  const f = n => Number(n.toFixed(2));
  const cx = 32, cy = 32, rIn = 10.5, rOut = 23.2;
  const pt = (r, deg) => {
    const a = (deg - 90) * Math.PI / 180;
    return [f(cx + r * Math.cos(a)), f(cy + r * Math.sin(a))];
  };
  const sectorPath = (a0, a1) => {
    const [x1, y1] = pt(rOut, a0);
    const [x2, y2] = pt(rOut, a1);
    const [x3, y3] = pt(rIn, a1);
    const [x4, y4] = pt(rIn, a0);
    return `M${x1} ${y1} A${rOut} ${rOut} 0 0 1 ${x2} ${y2} L${x3} ${y3} A${rIn} ${rIn} 0 0 0 ${x4} ${y4} Z`;
  };

  const secs = [];
  for (let i = 0; i < 6; i++) {
    const a0 = i * 60 - 30 + 5.2;
    const a1 = i * 60 + 30 - 5.2;
    const fill = i === 0 ? "url(#cgold)" : i === 1 ? "#D88722" : "#303640";
    secs.push(`    <path d="${sectorPath(a0, a1)}" fill="${fill}"/>`);
  }

  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
  <defs>
    <linearGradient id="ctile" x1="0.1" y1="0" x2="0.9" y2="1">
      <stop offset="0%" stop-color="#F4EEE5"/>
      <stop offset="100%" stop-color="#B3A89A"/>
    </linearGradient>
    <linearGradient id="cgold" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#FFD16E"/>
      <stop offset="100%" stop-color="#E88924"/>
    </linearGradient>
  </defs>
  <rect x="2" y="2" width="60" height="60" rx="14" fill="url(#ctile)" stroke="#3A332B" stroke-width="3"/>
  <circle cx="32" cy="33.2" r="23.6" fill="#2B241C" opacity="0.28"/>
  <circle cx="32" cy="32" r="23.6" fill="#14171B"/>
${secs.join("\n")}
  <circle cx="32" cy="32" r="9.8" fill="#E9E1D4" stroke="#16191E" stroke-width="2"/>
  <circle cx="32" cy="32" r="4.3" fill="#F5A028"/>
</svg>
`;
}

// ---------- Minimal Pure-Node RGBA PNG Codec ----------
const CRC_TABLE = new Uint32Array(256);
for (let n = 0; n < 256; n++) {
  let c = n;
  for (let k = 0; k < 8; k++) c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
  CRC_TABLE[n] = c >>> 0;
}
function crc32(buf) {
  let c = 0xffffffff;
  for (let i = 0; i < buf.length; i++) c = CRC_TABLE[(c ^ buf[i]) & 0xff] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}
function pngChunk(type, data) {
  const t = Buffer.from(type, "ascii");
  const len = Buffer.alloc(4);
  len.writeUInt32BE(data.length, 0);
  const crcBuf = Buffer.alloc(4);
  crcBuf.writeUInt32BE(crc32(Buffer.concat([t, data])), 0);
  return Buffer.concat([len, t, data, crcBuf]);
}
function decodePng(buf) {
  let pos = 8, width = 0, height = 0, bitDepth = 0, colorType = 0;
  const idat = [];
  while (pos < buf.length) {
    const len = buf.readUInt32BE(pos);
    const type = buf.toString("ascii", pos + 4, pos + 8);
    const data = buf.subarray(pos + 8, pos + 8 + len);
    pos += 12 + len;
    if (type === "IHDR") {
      width = data.readUInt32BE(0);
      height = data.readUInt32BE(4);
      bitDepth = data[8];
      colorType = data[9];
    } else if (type === "IDAT") {
      idat.push(data);
    } else if (type === "IEND") {
      break;
    }
  }
  if (bitDepth !== 8 || (colorType !== 6 && colorType !== 2)) {
    throw new Error(`Unsupported PNG format: bitDepth=${bitDepth}, colorType=${colorType}`);
  }
  const bpp = colorType === 6 ? 4 : 3;
  const stride = width * bpp;
  const raw = zlib.inflateSync(Buffer.concat(idat));
  const pixels = Buffer.alloc(width * height * 4);
  const prev = Buffer.alloc(stride);
  const cur = Buffer.alloc(stride);

  const paeth = (a, b, c) => {
    const p = a + b - c;
    const pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c);
    return (pa <= pb && pa <= pc) ? a : (pb <= pc ? b : c);
  };

  for (let y = 0; y < height; y++) {
    const filter = raw[y * (stride + 1)];
    for (let x = 0; x < stride; x++) {
      const val = raw[y * (stride + 1) + 1 + x];
      const a = x >= bpp ? cur[x - bpp] : 0;
      const b = prev[x];
      const c = x >= bpp ? prev[x - bpp] : 0;
      let out = val;
      if (filter === 1) out = (val + a) & 0xff;
      else if (filter === 2) out = (val + b) & 0xff;
      else if (filter === 3) out = (val + ((a + b) >> 1)) & 0xff;
      else if (filter === 4) out = (val + paeth(a, b, c)) & 0xff;
      cur[x] = out;
    }
    for (let x = 0; x < width; x++) {
      const si = x * bpp, di = (y * width + x) * 4;
      pixels[di] = cur[si];
      pixels[di + 1] = cur[si + 1];
      pixels[di + 2] = cur[si + 2];
      pixels[di + 3] = bpp === 4 ? cur[si + 3] : 255;
    }
    cur.copy(prev);
  }
  return { width, height, pixels };
}
function encodePng(width, height, rgba) {
  const raw = Buffer.alloc(height * (1 + width * 4));
  for (let y = 0; y < height; y++) {
    raw[y * (1 + width * 4)] = 0;
    rgba.copy(raw, y * (1 + width * 4) + 1, y * width * 4, (y + 1) * width * 4);
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(width, 0);
  ihdr.writeUInt32BE(height, 4);
  ihdr[8] = 8; // bit depth
  ihdr[9] = 6; // RGBA
  return Buffer.concat([
    Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
    pngChunk("IHDR", ihdr),
    pngChunk("IDAT", zlib.deflateSync(raw, { level: 9 })),
    pngChunk("IEND", Buffer.alloc(0))
  ]);
}
function cropPng(src, x0, y0, w, h) {
  const out = Buffer.alloc(w * h * 4);
  for (let y = 0; y < h; y++) {
    const s = ((y0 + y) * src.width + x0) * 4;
    src.pixels.copy(out, y * w * 4, s, s + w * 4);
  }
  return { width: w, height: h, pixels: out };
}
function encodeDib32(size, rgba) {
  // BITMAPINFOHEADER (40 bytes) + bottom-up 32-bit BGRA XOR mask + 1-bit AND mask
  const xorBytes = size * size * 4;
  const andRowStride = ((size + 31) >> 5) << 2; // 4-byte aligned
  const andBytes = andRowStride * size;
  const buf = Buffer.alloc(40 + xorBytes + andBytes);

  buf.writeUInt32LE(40, 0);          // biSize
  buf.writeInt32LE(size, 4);         // biWidth
  buf.writeInt32LE(size * 2, 8);     // biHeight (XOR + AND)
  buf.writeUInt16LE(1, 12);          // biPlanes
  buf.writeUInt16LE(32, 14);         // biBitCount
  buf.writeUInt32LE(0, 16);          // BI_RGB
  buf.writeUInt32LE(xorBytes + andBytes, 20);

  for (let y = 0; y < size; y++) {
    const srcY = size - 1 - y; // bottom-up
    for (let x = 0; x < size; x++) {
      const si = (srcY * size + x) * 4;
      const di = 40 + (y * size + x) * 4;
      buf[di] = rgba[si + 2];     // B
      buf[di + 1] = rgba[si + 1]; // G
      buf[di + 2] = rgba[si];     // R
      buf[di + 3] = rgba[si + 3]; // A
    }
  }

  // AND mask (1 = transparent, 0 = opaque)
  for (let y = 0; y < size; y++) {
    const srcY = size - 1 - y;
    const rowOff = 40 + xorBytes + y * andRowStride;
    for (let x = 0; x < size; x++) {
      const alpha = rgba[(srcY * size + x) * 4 + 3];
      if (alpha < 16) {
        buf[rowOff + (x >> 3)] |= (0x80 >> (x & 7));
      }
    }
  }
  return buf;
}

function packIco(entries) {
  const count = entries.length;
  const header = Buffer.alloc(6 + count * 16);
  header.writeUInt16LE(0, 0); // reserved
  header.writeUInt16LE(1, 2); // type = 1 (ICO)
  header.writeUInt16LE(count, 4);
  let offset = header.length;
  const bodies = [];
  entries.forEach((e, idx) => {
    const base = 6 + idx * 16;
    header[base] = e.size >= 256 ? 0 : e.size;
    header[base + 1] = e.size >= 256 ? 0 : e.size;
    header[base + 2] = 0; // palette
    header[base + 3] = 0;
    header.writeUInt16LE(1, base + 4); // planes
    header.writeUInt16LE(32, base + 6); // bpp
    header.writeUInt32LE(e.data.length, base + 8);
    header.writeUInt32LE(offset, base + 12);
    offset += e.data.length;
    bodies.push(e.data);
  });
  return Buffer.concat([header, ...bodies]);
}

function findEdge() {
  const candidates = [
    "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
    "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
    "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe"
  ];
  for (const c of candidates) {
    if (fs.existsSync(c)) return c;
  }
  throw new Error("Microsoft Edge / Chrome executable not found.");
}

function main() {
  fs.mkdirSync(resDir, { recursive: true });
  const svg = buildC5Svg();
  const compactSvg = buildCompactSvg();
  fs.writeFileSync(svgOut, svg, "utf8");
  console.log("Wrote SVG:", svgOut);

  const sizes = [16, 24, 32, 48, 64, 128, 256];
  const gap = 16;
  let xCursor = gap;
  const slots = sizes.map(sz => {
    const slot = { size: sz, x: xCursor, y: 0 };
    xCursor += sz + gap;
    return slot;
  });
  const sheetW = xCursor;
  const sheetH = 256;

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "rotopad-icon-"));
  try {
    const htmlPath = path.join(tmpDir, "sheet.html");
    const shotPath = path.join(tmpDir, "sheet.png");
    const imgsHtml = slots.map(s =>
      `<div style="position:absolute;left:${s.x}px;top:${s.y}px;width:${s.size}px;height:${s.size}px;">${s.size <= 32 ? compactSvg : svg}</div>`
    ).join("\n");

    fs.writeFileSync(htmlPath, `<!DOCTYPE html><html><head><style>
      *{margin:0;padding:0;box-sizing:border-box}
      html,body{width:${sheetW}px;height:${sheetH}px;background:transparent;overflow:hidden}
      svg{width:100%;height:100%;display:block}
    </style></head><body>${imgsHtml}</body></html>`, "utf8");

    const edge = findEdge();
    execFileSync(edge, [
      "--headless=new",
      "--disable-gpu",
      "--hide-scrollbars",
      "--default-background-color=00000000",
      `--window-size=${sheetW},${sheetH}`,
      "--force-device-scale-factor=1",
      `--screenshot=${shotPath}`,
      "file:///" + htmlPath.replace(/\\/g, "/")
    ], { stdio: "pipe" });

    const sheet = decodePng(fs.readFileSync(shotPath));
    // Verify transparency (top-left pixel must be alpha=0)
    if (sheet.pixels[3] !== 0) {
      throw new Error(`Expected transparent background (alpha=0), got alpha=${sheet.pixels[3]}`);
    }

    // Official Windows ICO convention (also required by .NET Win32 resource compiler):
    // sizes < 256 use 32-bit BGRA DIB; 256x256 uses PNG.
    const icoEntries = sizes.map((sz, i) => {
      const slot = slots[i];
      const cropped = cropPng(sheet, slot.x, slot.y, sz, sz);
      const data = sz >= 256
        ? encodePng(sz, sz, cropped.pixels)
        : encodeDib32(sz, cropped.pixels);
      return { size: sz, data };
    });

    const icoBuf = packIco(icoEntries);
    fs.writeFileSync(icoOut, icoBuf);
    console.log(`Wrote ICO: ${icoOut} (${icoBuf.length} bytes, ${sizes.length} frames: ${sizes.join("/")})`);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

main();
