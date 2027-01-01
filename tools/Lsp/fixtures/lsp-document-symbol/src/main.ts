export namespace Demo {
  export interface Shape<T> {
    readonly label: string;
    area(scale: number): number;
    (input: string): void;
    new (value: number): Shape<number>;
    [key: string]: unknown;
  }

  export enum Color {
    Red = 1,
    Blue,
  }

  export class Box<T> implements Shape<T> {
    public label = "box";
    private static count = 0;

    constructor(public value: T, private readonly hidden: number) {
      const local = value;
    }

    get current(): T {
      return this.value;
    }

    set current(next: T) {
      this.value = next;
    }

    area(scale: number): number {
      const inner = () => scale;
      return inner();
    }
  }

  export type Alias = Shape<string>;
  export const helper = (input: string) => {
    const nested = function inner() {
      return input;
    };
    return nested();
  };
}

/* 😀 */ export function afterEmoji(value: number): number {
  return value;
}

export const objectValue = {
  property: 1,
  method() {
    const local = 2;
    return local;
  },
};
