import { createHash } from 'node:crypto';
import { mkdir, readFile, readdir, rm, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';

const scriptDirectory = path.dirname(fileURLToPath(import.meta.url));
const projectRoot = path.resolve(scriptDirectory, '..');
const artifactsRoot = path.join(projectRoot, 'artifacts', 'assets');
const sourceOutputRoot = path.join(artifactsRoot, 'source');

const expectedHtmlFiles = [
  '#about.html',
  'contact.html',
  'download.html',
  'landing.html',
  'lessons.html',
  'onboarding.html',
  'profile.html',
  'sign.html',
  'watch [slug].html',
];

const expectedAssets = [
  {
    id: 'AST-01',
    sha256: 'ab2d847fbc7156640e57239939fcf081fe117566826437a67918eafb8f350886',
    bytes: 704519,
    width: 1200,
    height: 896,
    occurrences: 3,
    sources: ['#about.html', 'onboarding.html'],
  },
  {
    id: 'AST-02',
    sha256: 'c285a6f683ccc80965ad66c36ddbb06e064ba29a4a2672012611ee69a8ee8860',
    bytes: 846324,
    width: 1376,
    height: 768,
    occurrences: 4,
    sources: ['#about.html', 'onboarding.html', 'sign.html', 'watch [slug].html'],
  },
  {
    id: 'AST-03',
    sha256: 'c5e338f13012fe72b96aa0d07dacb3f231574a706818c4705685bd938052557d',
    bytes: 703380,
    width: 1200,
    height: 896,
    occurrences: 2,
    sources: ['#about.html', 'onboarding.html'],
  },
  {
    id: 'AST-04',
    sha256: '9f25864380f2f5c3e5f262d52a475b981e06e5ee1dd93b4f1d641b288cd2aa7c',
    bytes: 671876,
    width: 768,
    height: 1376,
    occurrences: 2,
    sources: ['landing.html', 'onboarding.html'],
  },
  {
    id: 'AST-05',
    sha256: '08301d959c7aae1b8e76a1d60fb1010dc344856bf1f63fb4e1f85f11fcd4715c',
    bytes: 44697,
    width: 840,
    height: 469,
    occurrences: 6,
    sources: ['lessons.html'],
  },
  {
    id: 'AST-06',
    sha256: '22c9175544ad0910af99f2962352051fc5d67fcaa11c81ea22e7f263f556757a',
    bytes: 70821,
    width: 840,
    height: 469,
    occurrences: 3,
    sources: ['lessons.html'],
  },
  {
    id: 'AST-07',
    sha256: '642bbd142d521ef1f4fed7ab39822e39a38135a05c190caf4523295658c972a8',
    bytes: 602404,
    width: 1024,
    height: 1024,
    occurrences: 2,
    sources: ['onboarding.html', 'profile.html'],
  },
];

const deliveryPlan = {
  'AST-01': {
    slug: 'collaborative-lesson-planning',
    directory: 'editorial',
    widths: [480, 768, 1200],
    subject: 'Two colleagues reviewing a lesson on a laptop at a sunlit shared table',
    altGuidance: 'زميلان يراجعان محتوى تعليمياً على حاسوب محمول في مساحة عمل مشمسة',
    usage: 'About and onboarding collaborative-learning editorial image',
  },
  'AST-02': {
    slug: 'freelance-workspace-wide',
    directory: 'editorial',
    widths: [480, 768, 1376],
    subject: 'Wide sunlit freelance desk with code on a laptop, Arabic books, notebooks, coffee, incense, and plants',
    altGuidance: 'مكتب عمل حر فيه حاسوب محمول ودفاتر وكتب ونبات',
    usage: 'About/onboarding editorial; sign-in lesson preview; decorative watch background',
    omittedWidths: [{ width: 1200, reason: 'Only 12.8% narrower than the 1376px source; 768px and 1376px provide the useful breakpoints.' }],
  },
  'AST-03': {
    slug: 'sketching-mobile-app-wireframes',
    directory: 'editorial',
    widths: [480, 768, 1200],
    subject: 'Close-up of hands sketching mobile-app wireframes in a notebook beside a laptop and coffee',
    altGuidance: 'يد ترسم مخطط واجهات تطبيق في دفتر بجوار حاسوب محمول',
    usage: 'About/onboarding editorial image for lesson and interface planning',
  },
  'AST-04': {
    slug: 'freelancer-portrait-in-workspace',
    directory: 'editorial',
    widths: [384, 768],
    subject: 'Portrait of a seated man gesturing in a warm office with a laptop and bookshelves',
    altGuidance: 'رجل يجلس في مساحة عمل دافئة ويشير أثناء الحديث أمام حاسوب محمول',
    usage: 'Landing short-video preview and onboarding starting-point editorial image',
  },
  'AST-05': {
    slug: 'lesson-presenter-at-laptop',
    directory: 'lessons',
    widths: [420, 840],
    subject: 'Smiling lesson presenter in a dark sweater gesturing behind a laptop in a book-lined room',
    altGuidance: 'مقدم درس يجلس خلف حاسوب محمول ويشير بيده',
    usage: 'Shared catalog/watch poster and compact user avatar in lessons.html',
  },
  'AST-06': {
    slug: 'freelance-workspace-overhead',
    directory: 'lessons',
    widths: [420, 840],
    subject: 'Tighter overhead freelance desk with laptop code, Arabic books, handwritten notebooks, coffee, incense, and plants',
    altGuidance: 'منظر علوي لمكتب عمل حر فيه حاسوب محمول ودفاتر وكتب',
    usage: 'Alternate lesson poster for lesson records 2, 4, and 6',
  },
  'AST-07': {
    slug: 'design-tools-illustration',
    directory: 'profile',
    widths: [512, 1024],
    subject: 'Geometric illustration of design papers, dividers, a compass, pencil, ruler, and tape on an off-white ground',
    altGuidance: 'رسم توضيحي لأدوات التصميم والفرجار والأقلام والمسطرة',
    usage: 'Onboarding completion and profile workspace illustration; not a logo',
  },
};

const webpEncoding = { quality: 82, effort: 4, smartSubsample: true };
const reviewEncoding = { format: 'jpeg', quality: 90, mozjpeg: true };

const base64DataUriPattern = /data:([a-zA-Z0-9.+-]+\/[a-zA-Z0-9.+-]+)((?:;[a-zA-Z0-9._-]+=[^;,]+)*);base64,([A-Za-z0-9+/=\r\n\t ]+)/g;
const canonicalBase64Pattern = /^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$/;
const supportedRasterMimes = new Set([
  'image/jpeg',
  'image/png',
  'image/gif',
  'image/webp',
  'image/avif',
  'image/tiff',
]);

function sha256(buffer) {
  return createHash('sha256').update(buffer).digest('hex');
}

function portablePath(absolutePath) {
  return path.relative(projectRoot, absolutePath).split(path.sep).join('/');
}

function resolveOwnedPath(root, ...segments) {
  const resolvedRoot = path.resolve(root);
  const target = path.resolve(resolvedRoot, ...segments);
  const relative = path.relative(resolvedRoot, target);
  if (relative === '..' || relative.startsWith(`..${path.sep}`) || path.isAbsolute(relative)) {
    throw new Error(`Refusing to write outside ${resolvedRoot}: ${target}`);
  }
  return target;
}

async function writeIfChanged(filePath, bytes) {
  const nextBytes = Buffer.isBuffer(bytes) ? bytes : Buffer.from(bytes);
  let existing;
  try {
    existing = await readFile(filePath);
  } catch (error) {
    if (error.code !== 'ENOENT') throw error;
  }
  if (existing && existing.equals(nextBytes)) return false;
  await mkdir(path.dirname(filePath), { recursive: true });
  await writeFile(filePath, nextBytes);
  return true;
}

function parseArguments(argv) {
  let sourceRoot = path.resolve(projectRoot, '..', 'MostaqlK-Web');
  let sourceRootProvided = false;
  for (let index = 0; index < argv.length; index += 1) {
    const argument = argv[index];
    if (argument === '--source-root') {
      if (sourceRootProvided || index + 1 >= argv.length) {
        throw new Error('Usage: node scripts/recover-assets.mjs [--source-root <directory>|<directory>]');
      }
      sourceRoot = path.resolve(argv[index + 1]);
      sourceRootProvided = true;
      index += 1;
    } else if (argument.startsWith('--source-root=')) {
      if (sourceRootProvided || !argument.slice('--source-root='.length)) {
        throw new Error('Usage: node scripts/recover-assets.mjs [--source-root <directory>|<directory>]');
      }
      sourceRoot = path.resolve(argument.slice('--source-root='.length));
      sourceRootProvided = true;
    } else if (!argument.startsWith('-') && !sourceRootProvided) {
      sourceRoot = path.resolve(argument);
      sourceRootProvided = true;
    } else {
      throw new Error(`Unknown or duplicate argument: ${argument}`);
    }
  }
  return sourceRoot;
}

function detectMime(buffer, declaredMime) {
  if (buffer[0] === 0xff && buffer[1] === 0xd8 && buffer[2] === 0xff) return 'image/jpeg';
  if (buffer.subarray(0, 8).equals(Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]))) return 'image/png';
  const gifHeader = buffer.subarray(0, 6).toString('ascii');
  if (gifHeader === 'GIF87a' || gifHeader === 'GIF89a') return 'image/gif';
  if (buffer.subarray(0, 4).toString('ascii') === 'RIFF' && buffer.subarray(8, 12).toString('ascii') === 'WEBP') {
    return 'image/webp';
  }
  if (buffer.subarray(4, 8).toString('ascii') === 'ftyp') {
    const brand = buffer.subarray(8, 12).toString('ascii');
    if (brand === 'avif' || brand === 'avis') return 'image/avif';
  }
  if (buffer.subarray(0, 4).equals(Buffer.from([73, 73, 42, 0])) || buffer.subarray(0, 4).equals(Buffer.from([77, 77, 0, 42]))) {
    return 'image/tiff';
  }
  if (buffer.subarray(0, 4).toString('ascii') === 'wOFF') return 'font/woff';
  if (buffer.subarray(0, 4).toString('ascii') === 'wOF2') return 'font/woff2';
  if (buffer.subarray(0, 4).toString('ascii') === 'OTTO') return 'font/otf';
  if (buffer.subarray(0, 4).equals(Buffer.from([0, 1, 0, 0]))) return 'font/ttf';

  const svgHead = buffer.toString('utf8', 0, Math.min(buffer.length, 4096));
  if (/<(?:svg:)?svg\b/i.test(svgHead)) return 'image/svg+xml';
  return declaredMime || 'application/octet-stream';
}

function inspectSvgSafety(text) {
  const checks = [
    { check: 'script-elements', unsafe: /<script\b/i.test(text) },
    { check: 'event-handlers', unsafe: /\son[a-z]+\s*=/i.test(text) },
    {
      check: 'external-href',
      unsafe: [...text.matchAll(/(?:href|xlink:href)\s*=\s*["']([^"']+)["']/gi)].some((match) =>
        /^(?:(?:https?:)?\/\/|(?:javascript|data|file|ftp):)/i.test(match[1]),
      ),
    },
    { check: 'css-import', unsafe: /@import\b/i.test(text) },
    {
      check: 'external-url',
      unsafe: /url\(\s*["']?(?:(?:https?:)?\/\/|(?:javascript|data|file|ftp):)/i.test(text),
    },
  ];
  return {
    flags: checks.filter((entry) => entry.unsafe).map((entry) => entry.check),
    checks,
  };
}

function decodeBase64(payload, context) {
  const compact = payload.replace(/\s+/g, '');
  if (!compact || compact.length % 4 !== 0 || !canonicalBase64Pattern.test(compact)) {
    throw new Error(`${context}: malformed or non-canonical Base64 payload`);
  }
  const decoded = Buffer.from(compact, 'base64');
  if (decoded.toString('base64') !== compact) {
    throw new Error(`${context}: Base64 payload did not round-trip canonically`);
  }
  return decoded;
}

function compareStringArrays(actual, expected) {
  return actual.length === expected.length && actual.every((value, index) => value === expected[index]);
}

async function listFiles(root) {
  const files = [];
  async function visit(directory) {
    const entries = await readdir(directory, { withFileTypes: true });
    entries.sort((left, right) => left.name.localeCompare(right.name));
    for (const entry of entries) {
      const entryPath = path.join(directory, entry.name);
      if (entry.isDirectory()) {
        await visit(entryPath);
      } else if (entry.isFile()) {
        files.push(entryPath);
      }
    }
  }
  await visit(root);
  return files;
}

async function pruneGeneratedFiles(root, expectedPaths, preservedRoots = []) {
  let files;
  try {
    files = await listFiles(root);
  } catch (error) {
    if (error.code === 'ENOENT') return 0;
    throw error;
  }
  const expected = new Set(expectedPaths.map((filePath) => path.resolve(filePath)));
  const preserved = preservedRoots.map((directory) => path.resolve(directory));
  let removed = 0;
  for (const filePath of files) {
    if (expected.has(path.resolve(filePath))) continue;
    if (preserved.some((directory) => filePath.startsWith(`${directory}${path.sep}`))) continue;
    await rm(filePath, { force: true });
    removed += 1;
  }
  return removed;
}

async function scanTree(root) {
  const files = await listFiles(root);
  const dataImageMatches = [];
  const largeBase64Matches = [];
  for (const filePath of files) {
    const bytes = await readFile(filePath);
    const searchable = bytes.toString('latin1');
    for (const match of searchable.matchAll(/data:image\//gi)) {
      dataImageMatches.push({ file: portablePath(filePath), byteOffset: match.index });
    }
    for (const match of searchable.matchAll(/[A-Za-z0-9+/]{256,}={0,2}/g)) {
      largeBase64Matches.push({ file: portablePath(filePath), byteOffset: match.index, characters: match[0].length });
    }
  }
  return {
    root: portablePath(root),
    filesScanned: files.length,
    dataImageMatches,
    largeBase64Matches,
    status: dataImageMatches.length === 0 && largeBase64Matches.length === 0 ? 'empty' : 'matches-found',
  };
}

function printValidationErrors(errors) {
  console.error(`Asset recovery failed with ${errors.length} validation error(s):`);
  for (const error of errors) console.error(`- ${error}`);
}

const sourceRoot = parseArguments(process.argv.slice(2));
const sourceFiles = await readdir(sourceRoot);
const htmlFiles = sourceFiles.filter((file) => file.endsWith('.html')).sort();
const errors = [];

if (!compareStringArrays(htmlFiles, expectedHtmlFiles)) {
  errors.push(`Expected exactly ${expectedHtmlFiles.length} HTML files (${expectedHtmlFiles.join(', ')}); found ${htmlFiles.length} (${htmlFiles.join(', ') || 'none'}).`);
}

const occurrences = [];
const decodedBuffers = new Map();
const sourceFileRecords = [];

for (const file of htmlFiles) {
  const sourcePath = path.join(sourceRoot, file);
  const sourceBytes = await readFile(sourcePath);
  const html = sourceBytes.toString('utf8');
  let fileOccurrenceCount = 0;

  for (const match of html.matchAll(base64DataUriPattern)) {
    const [, declaredMime, parameters, payload] = match;
    const context = `${file}:${html.slice(0, match.index).split('\n').length} occurrence ${fileOccurrenceCount + 1}`;
    let decoded;
    try {
      decoded = decodeBase64(payload, context);
    } catch (error) {
      errors.push(error.message);
      continue;
    }

    const detectedMime = detectMime(decoded, declaredMime);
    const record = {
      source: file,
      sourceLine: html.slice(0, match.index).split('\n').length,
      index: fileOccurrenceCount + 1,
      declaredMime,
      detectedMime,
      parameters: parameters || '',
      base64Characters: payload.length,
      compactBase64Characters: payload.replace(/\s+/g, '').length,
      decodedBytes: decoded.length,
      sha256: sha256(decoded),
    };

    decodedBuffers.set(record.sha256, decoded);

    if (record.detectedMime === 'image/svg+xml') {
      record.svgSafety = inspectSvgSafety(decoded.toString('utf8'));
      errors.push(`${context}: SVG is not a supported delivery raster; safety flags: ${record.svgSafety.flags.join(', ') || 'none'}.`);
    } else if (!supportedRasterMimes.has(record.detectedMime)) {
      errors.push(`${context}: unsupported embedded MIME ${record.detectedMime} (declared ${declaredMime}).`);
    } else {
      if (record.detectedMime !== declaredMime) {
        errors.push(`${context}: declared MIME ${declaredMime} does not match magic-byte MIME ${record.detectedMime}.`);
      }
      try {
        const metadata = await sharp(decoded, { failOn: 'error' }).metadata();
        if (!Number.isInteger(metadata.width) || !Number.isInteger(metadata.height) || metadata.width <= 0 || metadata.height <= 0) {
          throw new Error('Sharp returned invalid dimensions');
        }
        record.dimensions = { width: metadata.width, height: metadata.height };
        record.format = metadata.format || null;
      } catch (error) {
        errors.push(`${context}: Sharp could not validate ${record.detectedMime}: ${error.message}`);
      }
    }

    occurrences.push(record);
    fileOccurrenceCount += 1;
  }

  const dataUriCount = [...html.matchAll(/\bdata:/gi)].length;
  if (dataUriCount !== fileOccurrenceCount) {
    errors.push(`${file}: found ${dataUriCount} data: URI marker(s), but extracted ${fileOccurrenceCount} Base64 occurrence(s); malformed or non-Base64 data URIs are not allowed.`);
  }

  sourceFileRecords.push({
    file,
    bytes: sourceBytes.length,
    sha256: sha256(sourceBytes),
    base64Occurrences: fileOccurrenceCount,
  });
}

if (occurrences.length !== 22) {
  errors.push(`Expected 22 Base64 occurrences; found ${occurrences.length}.`);
}

const byHash = new Map();
for (const occurrence of occurrences) {
  const existing = byHash.get(occurrence.sha256);
  if (!existing) {
    byHash.set(occurrence.sha256, {
      ...occurrence,
      dimensions: occurrence.dimensions ? { ...occurrence.dimensions } : null,
      occurrences: 1,
      sources: [occurrence.source],
      references: [{ source: occurrence.source, sourceLine: occurrence.sourceLine, index: occurrence.index }],
    });
    continue;
  }

  existing.occurrences += 1;
  if (!existing.sources.includes(occurrence.source)) existing.sources.push(occurrence.source);
  existing.references.push({ source: occurrence.source, sourceLine: occurrence.sourceLine, index: occurrence.index });
  if (
    existing.dimensions?.width !== occurrence.dimensions?.width ||
    existing.dimensions?.height !== occurrence.dimensions?.height ||
    existing.decodedBytes !== occurrence.decodedBytes ||
    existing.detectedMime !== occurrence.detectedMime
  ) {
    errors.push(`Duplicate hash ${occurrence.sha256} has inconsistent dimensions, bytes, or MIME.`);
  }
}

if (byHash.size !== expectedAssets.length) {
  errors.push(`Expected ${expectedAssets.length} unique fingerprints; found ${byHash.size}.`);
}

const actualHashes = [...byHash.keys()].sort();
const expectedHashes = expectedAssets.map((asset) => asset.sha256).sort();
if (!compareStringArrays(actualHashes, expectedHashes)) {
  errors.push('Unique SHA-256 set differs from the seven approved source fingerprints.');
}

const uniqueAssets = [];
for (const expected of expectedAssets) {
  const actual = byHash.get(expected.sha256);
  if (!actual) continue;
  if (actual.decodedBytes !== expected.bytes) {
    errors.push(`${expected.id}: expected ${expected.bytes} source bytes; found ${actual.decodedBytes}.`);
  }
  if (actual.dimensions?.width !== expected.width || actual.dimensions?.height !== expected.height) {
    errors.push(`${expected.id}: expected ${expected.width}x${expected.height}; found ${actual.dimensions?.width || '?'}x${actual.dimensions?.height || '?'}.`);
  }
  if (actual.occurrences !== expected.occurrences) {
    errors.push(`${expected.id}: expected ${expected.occurrences} occurrences; found ${actual.occurrences}.`);
  }
  if (!compareStringArrays(actual.sources, expected.sources)) {
    errors.push(`${expected.id}: expected sources ${expected.sources.join(', ')}; found ${actual.sources.join(', ')}.`);
  }

  const sourceFile = `artifacts/assets/source/${expected.id.toLowerCase()}-${expected.sha256.slice(0, 12)}.jpg`;
  uniqueAssets.push({
    id: expected.id,
    ...actual,
    expected: {
      bytes: expected.bytes,
      width: expected.width,
      height: expected.height,
      occurrences: expected.occurrences,
      sources: expected.sources,
    },
    sourceFile,
  });
}

const svgOccurrences = occurrences.filter((occurrence) => occurrence.detectedMime === 'image/svg+xml');
const fontOccurrences = occurrences.filter((occurrence) => occurrence.detectedMime.startsWith('font/'));
if (svgOccurrences.length !== 0) errors.push(`Expected no SVG occurrences; found ${svgOccurrences.length}.`);
if (fontOccurrences.length !== 0) errors.push(`Expected no embedded font occurrences; found ${fontOccurrences.length}.`);

if (errors.length > 0) {
  printValidationErrors(errors);
  process.exitCode = 1;
} else {
  const publicImagesRoot = path.join(projectRoot, 'public', 'images');
  const reviewRoot = path.join(artifactsRoot, 'review');
  const expectedSourcePaths = uniqueAssets.map((asset) => resolveOwnedPath(projectRoot, asset.sourceFile));
  const expectedDeliveryPaths = [];
  const expectedReviewPaths = [];

  await mkdir(sourceOutputRoot, { recursive: true });
  for (const asset of uniqueAssets) {
    const outputPath = resolveOwnedPath(projectRoot, asset.sourceFile);
    const sourceBytes = decodedBuffers.get(asset.sha256);
    await writeIfChanged(outputPath, sourceBytes);
    const written = await readFile(outputPath);
    if (!written.equals(sourceBytes) || sha256(written) !== asset.sha256) {
      throw new Error(`${asset.id}: extracted source JPEG failed byte-for-byte read-back verification.`);
    }
  }

  const deliveryAssets = [];
  const webpBuffers = new Map();
  for (const asset of uniqueAssets) {
    const plan = deliveryPlan[asset.id];
    if (!plan) throw new Error(`No visual delivery plan exists for ${asset.id}.`);
    const sourceWidth = asset.dimensions.width;
    const sourceHeight = asset.dimensions.height;
    if (!plan.widths.includes(sourceWidth)) {
      throw new Error(`${asset.id}: delivery widths must retain the source-width maximum ${sourceWidth}.`);
    }
    if (plan.widths.some((width) => !Number.isInteger(width) || width <= 0 || width > sourceWidth)) {
      throw new Error(`${asset.id}: delivery ladder contains an invalid width or would upscale.`);
    }
    if (!compareStringArrays(plan.widths, [...plan.widths].sort((left, right) => left - right))) {
      throw new Error(`${asset.id}: delivery widths must be unique and ascending.`);
    }

    const variants = [];
    for (const width of plan.widths) {
      const relativePath = `public/images/${plan.directory}/${plan.slug}-${width}.webp`;
      const outputPath = resolveOwnedPath(projectRoot, relativePath);
      const { data, info } = await sharp(decodedBuffers.get(asset.sha256), { failOn: 'error' })
        .resize({ width, fit: 'inside', withoutEnlargement: true })
        .webp(webpEncoding)
        .toBuffer({ resolveWithObject: true });
      if (info.format !== 'webp' || info.width !== width || info.width > sourceWidth || info.height > sourceHeight) {
        throw new Error(`${asset.id}-${width}: encoder returned unexpected format or dimensions.`);
      }
      const proportionalHeight = Math.round((sourceHeight * width) / sourceWidth);
      if (Math.abs(info.height - proportionalHeight) > 1) {
        throw new Error(`${asset.id}-${width}: output aspect ratio changed; cropping or distortion detected.`);
      }

      await writeIfChanged(outputPath, data);
      const written = await readFile(outputPath);
      if (!written.equals(data)) throw new Error(`${relativePath}: WebP failed byte-for-byte read-back verification.`);
      const metadata = await sharp(written, { failOn: 'error' }).metadata();
      const metadataFieldsPresent = ['exif', 'icc', 'iptc', 'xmp', 'orientation', 'density'].filter((key) => metadata[key] != null);
      if (metadataFieldsPresent.length > 0) {
        throw new Error(`${relativePath}: metadata was not stripped (${metadataFieldsPresent.join(', ')}).`);
      }

      const variant = {
        file: relativePath,
        width: info.width,
        height: info.height,
        bytes: written.length,
        sha256: sha256(written),
        format: 'webp',
        quality: webpEncoding.quality,
        effort: webpEncoding.effort,
        smartSubsample: webpEncoding.smartSubsample,
        sourceBytes: asset.decodedBytes,
        savingsBytes: asset.decodedBytes - written.length,
        savingsPercent: Number(((1 - written.length / asset.decodedBytes) * 100).toFixed(2)),
        metadataStripped: true,
        cropped: false,
        upscaled: false,
        fullComposition: true,
      };
      variants.push(variant);
      webpBuffers.set(relativePath, written);
      expectedDeliveryPaths.push(outputPath);
    }

    const largest = variants.find((variant) => variant.width === sourceWidth);
    const reviewRelativePath = `artifacts/assets/review/${plan.slug}-${sourceWidth}-review.jpg`;
    const reviewPath = resolveOwnedPath(projectRoot, reviewRelativePath);
    const reviewBytes = await sharp(webpBuffers.get(largest.file), { failOn: 'error' })
      .jpeg({ quality: reviewEncoding.quality, mozjpeg: reviewEncoding.mozjpeg })
      .toBuffer();
    await writeIfChanged(reviewPath, reviewBytes);
    const writtenReview = await readFile(reviewPath);
    if (!writtenReview.equals(reviewBytes)) throw new Error(`${reviewRelativePath}: review JPEG failed read-back verification.`);
    const reviewMetadata = await sharp(writtenReview, { failOn: 'error' }).metadata();
    if (reviewMetadata.format !== 'jpeg' || reviewMetadata.width !== sourceWidth || reviewMetadata.height !== sourceHeight) {
      throw new Error(`${reviewRelativePath}: review JPEG dimensions do not match the source-width WebP.`);
    }
    expectedReviewPaths.push(reviewPath);

    const allVariantsBytes = variants.reduce((total, variant) => total + variant.bytes, 0);
    deliveryAssets.push({
      id: asset.id,
      sourceSha256: asset.sha256,
      sourceFile: asset.sourceFile,
      sourceWidth,
      sourceHeight,
      sourceBytes: asset.decodedBytes,
      name: plan.slug,
      subject: plan.subject,
      altGuidance: plan.altGuidance,
      usage: plan.usage,
      directory: plan.directory,
      encoding: webpEncoding,
      omittedWidths: plan.omittedWidths || [],
      variants,
      largest: {
        ...largest,
        savingsBytes: asset.decodedBytes - largest.bytes,
        savingsPercent: Number(((1 - largest.bytes / asset.decodedBytes) * 100).toFixed(2)),
      },
      allVariantsBytes,
      allVariantsSavingsBytes: asset.decodedBytes - allVariantsBytes,
      allVariantsSavingsPercent: Number(((1 - allVariantsBytes / asset.decodedBytes) * 100).toFixed(2)),
      review: {
        file: reviewRelativePath,
        width: reviewMetadata.width,
        height: reviewMetadata.height,
        bytes: writtenReview.length,
        sha256: sha256(writtenReview),
        format: 'jpeg',
        quality: reviewEncoding.quality,
        mozjpeg: reviewEncoding.mozjpeg,
        derivedFrom: largest.file,
      },
    });
  }

  const prunedSourceFiles = await pruneGeneratedFiles(sourceOutputRoot, expectedSourcePaths);
  const prunedDeliveryFiles = await pruneGeneratedFiles(publicImagesRoot, expectedDeliveryPaths, [path.join(publicImagesRoot, 'brand')]);
  const prunedReviewFiles = await pruneGeneratedFiles(reviewRoot, expectedReviewPaths);

  const publicImagesScan = await scanTree(publicImagesRoot);
  const applicationSourceScan = await scanTree(path.join(projectRoot, 'src'));
  const scanErrors = [];
  for (const scan of [publicImagesScan, applicationSourceScan]) {
    if (scan.status !== 'empty') {
      scanErrors.push(`${scan.root}: embedded-data scan found ${scan.dataImageMatches.length} data:image marker(s) and ${scan.largeBase64Matches.length} large Base64-like sequence(s).`);
    }
  }

  if (scanErrors.length > 0) {
    printValidationErrors(scanErrors);
    process.exitCode = 1;
  } else {
    const sourceUniqueBytes = uniqueAssets.reduce((total, asset) => total + asset.decodedBytes, 0);
    const sourceOccurrenceBytes = occurrences.reduce((total, occurrence) => total + occurrence.decodedBytes, 0);
    const deliveryFiles = deliveryAssets.flatMap((asset) => asset.variants);
    const deliveryBytes = deliveryFiles.reduce((total, variant) => total + variant.bytes, 0);
    const largestDeliveryBytes = deliveryAssets.reduce((total, asset) => total + asset.largest.bytes, 0);
    const reviewBytesTotal = deliveryAssets.reduce((total, asset) => total + asset.review.bytes, 0);
    const report = {
      schemaVersion: 2,
      phase: 'optimized-delivery',
      sourceRoot,
      defaultCommand: 'node scripts/recover-assets.mjs',
      runtime: {
        node: process.version,
        sharp: sharp.versions.sharp,
        vips: sharp.versions.vips,
        webp: sharp.versions.webp,
      },
      counts: {
        htmlFiles: htmlFiles.length,
        dataUriOccurrences: occurrences.length,
        base64Occurrences: occurrences.length,
        uniqueRasters: byHash.size,
        duplicateOccurrences: occurrences.length - byHash.size,
        svgOccurrences: svgOccurrences.length,
        fontOccurrences: fontOccurrences.length,
        sourceJpegs: uniqueAssets.length,
        deliveryAssetFamilies: deliveryAssets.length,
        webpFiles: deliveryFiles.length,
        reviewJpegs: deliveryAssets.length,
      },
      validation: {
        status: 'passed',
        expectedHtmlFiles,
        expectedUniqueFingerprints: expectedAssets.length,
        expectedOccurrences: 22,
        duplicateDimensionConsistency: 'passed',
        canonicalBase64RoundTrip: 'passed',
        magicByteMimeValidation: 'passed',
        sourceReadBack: 'byte-for-byte passed',
        deliveryReadBack: 'byte-for-byte passed',
        noUpscale: 'passed',
        noCropOrAspectChange: 'passed',
        metadataStripping: 'passed',
      },
      encoding: webpEncoding,
      reviewEncoding,
      svgSafety: {
        status: 'not-applicable-no-svg-found',
        requiredChecks: ['script-elements', 'event-handlers', 'external-href', 'css-import', 'external-url'],
        occurrences: [],
      },
      safety: {
        unsafeDownloadIframeReused: false,
        externalImageServicesUsed: false,
        uploadsPerformed: false,
        newArtworkGenerated: false,
      },
      generatedFileSets: {
        expectedSourceFiles: expectedSourcePaths.length,
        expectedDeliveryFiles: expectedDeliveryPaths.length,
        expectedReviewFiles: expectedReviewPaths.length,
        prunedSourceFiles,
        prunedDeliveryFiles,
        prunedReviewFiles,
      },
      scans: {
        patterns: {
          dataImage: 'data:image',
          largeBase64: '[A-Za-z0-9+/]{256,}={0,2}',
        },
        publicImages: publicImagesScan,
        applicationSource: applicationSourceScan,
      },
      totals: {
        sourceUniqueBytes,
        sourceOccurrenceBytes,
        deliveryBytesAllVariants: deliveryBytes,
        deliveryBytesLargestOnly: largestDeliveryBytes,
        reviewBytes: reviewBytesTotal,
        allVariantsSavingsBytes: sourceUniqueBytes - deliveryBytes,
        allVariantsSavingsPercent: Number(((1 - deliveryBytes / sourceUniqueBytes) * 100).toFixed(2)),
        largestOnlySavingsBytes: sourceUniqueBytes - largestDeliveryBytes,
        largestOnlySavingsPercent: Number(((1 - largestDeliveryBytes / sourceUniqueBytes) * 100).toFixed(2)),
      },
      browserRendering: {
        status: 'documented-separately',
        reason: 'Recovery verifies files, dimensions, hashes, metadata, and review copies. Real-page rendering, responsive selection, RTL composition, alt text, crop behavior, clarity, and console/network checks are recorded separately in docs/requirements/asset-manifest.md and artifacts/deep-audit/baseline.json.',
      },
      sourceFiles: sourceFileRecords,
      uniqueAssets,
      deliveryAssets,
    };

    const reportPath = resolveOwnedPath(artifactsRoot, 'recovery-report.json');
    await writeIfChanged(reportPath, `${JSON.stringify(report, null, 2)}\n`);
    console.log(JSON.stringify({
      status: 'passed',
      htmlFiles: htmlFiles.length,
      base64Occurrences: occurrences.length,
      uniqueRasters: byHash.size,
      duplicateOccurrences: occurrences.length - byHash.size,
      svgOccurrences: svgOccurrences.length,
      fontOccurrences: fontOccurrences.length,
      sourceJpegs: uniqueAssets.length,
      deliveryAssetFamilies: deliveryAssets.length,
      webpFiles: deliveryFiles.length,
      reviewJpegs: deliveryAssets.length,
      sourceUniqueBytes,
      deliveryBytesAllVariants: deliveryBytes,
      allVariantsSavingsPercent: report.totals.allVariantsSavingsPercent,
      largestOnlySavingsPercent: report.totals.largestOnlySavingsPercent,
      publicImagesScan: publicImagesScan.status,
      applicationSourceScan: applicationSourceScan.status,
      browserRendering: report.browserRendering.status,
      report: portablePath(reportPath),
    }, null, 2));
  }
}
