import { main } from './fl-cli.mjs';
import { pack } from './fl-pack.mjs';

main(() => pack('dev', process.argv.slice(2)));
