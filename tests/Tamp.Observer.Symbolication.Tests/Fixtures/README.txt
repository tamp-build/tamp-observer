Real source-map fixture for the symbolication tests (ADR 0017).

checkout.js is the original source. app.min.js and app.min.js.map were produced from it by esbuild:

  esbuild checkout.js --bundle --minify --format=iife --global-name=shop --sourcemap --sources-content=true --outfile=app.min.js

stack.txt is the stack Node printed when the minified bundle (loaded as
https://app.example.test/assets/app.min.js) ran shop.cartTotal([{ qty: "x", price: 1 }]), plus one
trailing frame in a bundle with no uploaded map (vendor.min.js).
