export interface User {
    id: number;
    name: string;
}

export class Counter {
    count: number = 0;

    increment(step: number): number {
        return this.count + step;
    }
}

export function formatUser(user: User): string {
    return `${user.id}:${user.name}`;
}

export const modelTag = "model";
