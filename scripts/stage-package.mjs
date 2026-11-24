import { main } from './fl-cli.mjs';
import { stageOptions, stagePackage, reportPackage } from './fl-pack.mjs';

main(() => reportPackage(stagePackage(stageOptions(process.argv.slice(2)))));
