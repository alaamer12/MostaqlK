import { mkdir, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import sharp from "sharp";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const source = path.join(root, "Resources", "Images", "logo.png");
const output = path.join(root, "public", "images", "brand");

await mkdir(output, { recursive: true });

const logo = sharp(source).resize(1254, 1254, { fit: "inside", withoutEnlargement: true });
await logo.clone().webp({ quality: 90, effort: 5 }).toFile(path.join(output, "mostaqlk-logo.webp"));

const mark = sharp(source).extract({ left: 260, top: 200, width: 732, height: 732 }).resize(512, 512);
const markPng = await mark.clone().png({ compressionLevel: 9 }).toBuffer();
await writeFile(path.join(output, "mostaqlk-mark-512.png"), markPng);
await mark.clone().resize(192, 192).png({ compressionLevel: 9 }).toFile(path.join(root, "public", "manifest-icon-192.png"));
await mark.clone().resize(192, 192).webp({ quality: 88, effort: 5 }).toFile(path.join(output, "mostaqlk-mark-192.webp"));
await mark.clone().resize(512, 512).png({ compressionLevel: 9 }).toFile(path.join(root, "public", "manifest-icon-512.png"));
await mark.clone().resize(180, 180).png({ compressionLevel: 9 }).toFile(path.join(root, "public", "apple-touch-icon.png"));
await mark.clone().resize(32, 32).png({ compressionLevel: 9 }).toFile(path.join(root, "public", "favicon.png"));

const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="630" viewBox="0 0 1200 630">
  <defs>
    <style>
      .title { font-family: Arial, sans-serif; font-size: 86px; font-weight: 700; fill: #161922; }
      .subtitle { font-family: Arial, sans-serif; font-size: 34px; font-weight: 400; fill: #4b4842; }
      .eyebrow { font-family: Arial, sans-serif; font-size: 25px; font-weight: 700; fill: #176294; }
    </style>
  </defs>
  <rect width="1200" height="630" fill="#faf7f2"/>
  <circle cx="1050" cy="105" r="260" fill="#eaf4fb"/>
  <circle cx="80" cy="600" r="220" fill="#f3efe6"/>
  <g text-anchor="end">
    <text x="1110" y="190" class="eyebrow">ARABIC FREELANCE ACADEMY</text>
    <text x="1110" y="310" class="title">MostaqlK</text>
    <text x="1110" y="385" class="subtitle">Learn. Practice. Start.</text>
    <text x="1110" y="455" class="subtitle">Short lessons + Windows app</text>
  </g>
</svg>`;

const og = await sharp(Buffer.from(svg)).resize(1200, 630).composite([
  { input: markPng, top: 170, left: 90 },
]).png({ compressionLevel: 9 }).toBuffer();
await writeFile(path.join(output, "mostaqlk-og.png"), og);
await writeFile(path.join(root, "public", "opengraph-image.png"), og);

console.log("Generated brand logo, mark, favicon, manifest icons, Apple touch icon, and 1200x630 OG image.");
