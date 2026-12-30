export interface ChainValue {
  text: string;
}

export function leafValue(): ChainValue {
  return { text: "leaf-v1" };
}
