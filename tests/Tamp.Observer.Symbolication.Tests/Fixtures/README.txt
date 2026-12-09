Real source-map fixture for the symbolication tests (ADR 0017).

checkout.js is the original source. app.min.js and app.min.js.map were produced from it by esbuild:

  esbuild checkout.js --bundle --minify --format=iife --global-name=shop --sourcemap --sources-content=true --outfile=app.min.js

stack.txt is the stack Node printed when the minified bundle (loaded as
https://app.example.test/assets/app.min.js) ran shop.cartTotal([{ qty: "x", price: 1 }]), plus one
trailing frame in a bundle with no uploaded map (vendor.min.js).

unmapped.min.js.map is a hand-built map with explicit unmapped ranges (1-field segments), and
unmapped.expected.json is what Mozilla's source-map library (the npm package source-map, 0.6.1) answered for
it (TOBS-130). Both were made with that library's SourceMapGenerator and SourceMapConsumer; it is not a
dependency of this repo. The map was generated from these addMapping calls (line 1-based, column 0-based;
a call with no source is an unmapped segment):

  line 1: col 0 -> a.js 1:0 "alpha", col 10 unmapped, col 20 -> a.js 2:4, col 30 unmapped
  line 2: col 0 unmapped, col 5 -> b.js 3:2 "beta", col 15 unmapped
  line 3: (empty)
  line 4: col 4 unmapped
  line 5: col 3 -> a.js 4:0
  line 6: col 2 unmapped, col 8 -> b.js 1:6 "gamma", col 12 unmapped

and the expected positions are consumer.originalPositionFor({ line, column }) for lines 1-7 at a spread of
columns either side of every segment boundary. A null source means the library reported the position unmapped.
