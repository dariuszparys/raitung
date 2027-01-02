// Runs the renderer consumer in Node.js, where .NET lacks the same cryptography as in a browser.
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { dotnet } from './_framework/dotnet.js';

const output = process.argv[2];
if (!output) throw new Error('Supply the directory for the PDFs.');
const { getAssemblyExports, getConfig, runMain } = await dotnet.create();
const assembly = getConfig().mainAssemblyName;
const exitCode = await runMain(assembly, ['result']);
if (exitCode !== 0) throw new Error(`The renderer consumer returned ${exitCode}.`);
const { BrowserFiles } = await getAssemblyExports(assembly);
mkdirSync(output);
for (const name of BrowserFiles.List('result')) writeFileSync(join(output, name), BrowserFiles.Read('result', name));
