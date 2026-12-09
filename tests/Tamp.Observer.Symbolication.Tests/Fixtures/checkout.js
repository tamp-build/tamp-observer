// Fixture source for the symbolication tests: a tiny app whose minified bundle throws from a nested call.
export function parseQuantity(raw) {
  const n = Number(raw);
  if (!Number.isFinite(n)) {
    throw new TypeError("quantity is not a number: " + raw);
  }
  return n;
}

export function lineTotal(item) {
  const qty = parseQuantity(item.qty);
  return qty * item.price;
}

export function cartTotal(items) {
  let total = 0;
  for (const item of items) {
    total += lineTotal(item);
  }
  return total;
}
