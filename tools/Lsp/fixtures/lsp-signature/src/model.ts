export interface User {
    name: string;
    age: number;
}

export function formatUser(user: User, prefix?: string): string {
    return `${prefix ?? ">"}${user.name}:${user.age}`;
}
