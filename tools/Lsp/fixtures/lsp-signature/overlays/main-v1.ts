import { User, formatUser } from "./model";

function add(left: number, right: number): number {
    return left + right;
}

function outer(a: number, b: string, c: boolean): boolean {
    return c;
}

function inner(x: number, y: number): number {
    return x + y;
}

function overloaded(value: string): number;
function overloaded(value: number, strict: boolean): string;
function overloaded(value: string | number, strict?: boolean): string | number {
    return strict ? String(value) : value;
}

function identity<T extends string>(value: T, repeat: number): T {
    return value;
}

function configure(cfg: { a: number; b: number }): void {}

function overlayTarget(alpha: string, beta: number): boolean {
    return beta > 0;
}

const user: User = { name: "Ada", age: 36 };
add(1, 2);
add(/*😀*/ 1, 2);
outer((1 + 2), "a,b", true);
outer(inner(1, 2), "a,b", true);
formatUser(user, "pre");
overlayTarget("x", 1);
overloaded("x");
overloaded(1, true);
identity<string>("ok", 2);
configure({ a: 1, b: 2 });

add(;
add(1, ;
outer((1 + 2), "a,b", ;
outer(inner(1, 2), "a,b", ;
overloaded(1, ;
identity<string>("ok", ;
overlayTarget("x", ;
missingTarget(;

const noCall = 1;
add(
