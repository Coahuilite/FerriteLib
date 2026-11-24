import { main } from './fl-cli.mjs';
import { pack } from './fl-pack.mjs';

main(() => pack('steam', process.argv.slice(2)));
