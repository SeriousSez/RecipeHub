// Use the bundler pinned by the Angular build in package-lock.json.
const esbuild = require(require.resolve('esbuild', { paths: [require.resolve('@angular/build/package.json')] }));
esbuild.build({
    entryPoints: ['assistant/core.ts'], bundle: true, platform: 'neutral', format: 'iife',
    define: { MANAGED: 'true' },
    globalName: 'RecipeHubPlanner', target: 'es2020', outfile: '../.build/assistant/planner.js',
    plugins: [{name: 'deal-translations', setup(build) {
        build.onLoad({filter: /[\\/]i18n[\\/](da|en)\.json$/}, ({path}) =>
            ({loader: 'json', contents: JSON.stringify({deal: require(path).deal})}));
    }}]
}).catch(() => { process.exitCode = 1; });
