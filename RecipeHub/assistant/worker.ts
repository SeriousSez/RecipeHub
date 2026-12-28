import { readFileSync } from 'fs';
import { prepare } from './core';
process.stdout.write(JSON.stringify(prepare(JSON.parse(readFileSync(0,'utf8')))));
