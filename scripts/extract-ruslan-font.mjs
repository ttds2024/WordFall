import { readFile, writeFile } from 'node:fs/promises';
import { inflateRawSync } from 'node:zlib';

const archiveUrl = new URL('../src/fonts/Ruslan_Display.zip', import.meta.url);
const outputUrl = new URL('../src/fonts/RuslanDisplay-Regular.ttf', import.meta.url);
const zip = await readFile(archiveUrl);

let endOfCentralDirectory = -1;
const searchStart = Math.max(0, zip.length - 22 - 0xffff);
for (let offset = zip.length - 22; offset >= searchStart; offset--) {
  if (zip.readUInt32LE(offset) === 0x06054b50) {
    endOfCentralDirectory = offset;
    break;
  }
}
if (endOfCentralDirectory < 0) {
  throw new Error('Ruslan Display archive has no ZIP central directory.');
}

const entryCount = zip.readUInt16LE(endOfCentralDirectory + 10);
let entryOffset = zip.readUInt32LE(endOfCentralDirectory + 16);
const fonts = [];

for (let index = 0; index < entryCount; index++) {
  if (zip.readUInt32LE(entryOffset) !== 0x02014b50) {
    throw new Error('Invalid entry in Ruslan Display ZIP archive.');
  }
  const method = zip.readUInt16LE(entryOffset + 10);
  const compressedSize = zip.readUInt32LE(entryOffset + 20);
  const uncompressedSize = zip.readUInt32LE(entryOffset + 24);
  const nameLength = zip.readUInt16LE(entryOffset + 28);
  const extraLength = zip.readUInt16LE(entryOffset + 30);
  const commentLength = zip.readUInt16LE(entryOffset + 32);
  const localHeaderOffset = zip.readUInt32LE(entryOffset + 42);
  const name = zip.toString('utf8', entryOffset + 46, entryOffset + 46 + nameLength);

  if (/\\.(ttf|otf)$/i.test(name)) {
    const localNameLength = zip.readUInt16LE(localHeaderOffset + 26);
    const localExtraLength = zip.readUInt16LE(localHeaderOffset + 28);
    const dataOffset = localHeaderOffset + 30 + localNameLength + localExtraLength;
    const compressed = zip.subarray(dataOffset, dataOffset + compressedSize);
    const data =
      method === 0 ? compressed : method === 8 ? inflateRawSync(compressed) : undefined;

    if (!data) {
      throw new Error(`Unsupported compression method ${method} for ${name}`);
    }
    if (data.length !== uncompressedSize) {
      throw new Error(`Unexpected size for font file ${name}`);
    }
    fonts.push({ name, data });
  }

  entryOffset += 46 + nameLength + extraLength + commentLength;
}

if (fonts.length === 0) {
  throw new Error('No TTF or OTF font was found in Ruslan_Display.zip.');
}

fonts.sort((a, b) => Number(/regular/i.test(b.name)) - Number(/regular/i.test(a.name)));
await writeFile(outputUrl, fonts[0].data);
console.log(`Prepared Ruslan Display font from ${fonts[0].name}`);
