import { User, Counter, formatUser, modelTag } from "./model";

interface LocalShape {
    label: string;
    size: number;
    overlayField: boolean;
}

function greet(user: User, suffix: string) {
    const localCount = 2;
    const overlayOnly = "v1";
    type innerAlias = string;
    const message = formatUser(user);
    function innerHelper(value: number) {
        return value;
    }
    function defaultParamProbe(firstParam: number, firstCurrent = fir, firstLater: string): void {}
    const arrowDefaultProbe = (arrowFirst: number, arrowSecond = ar) => arrowFirst;
    {
        const hiddenInBlock = 1;
        hiddenInBlock;
    }
    {
        var hoistedBlock = 1;
    }
    hoistedBlock;
    laterLocal;
    const laterLocal = 9;
    // comment local
    /* block local */
    const stringMarker = "local";
    const templateMarker = `local`;
    const templateExprMarker = `x ${localCount}`;
    const regexMarker = /local/;
    /*😀*/ localCount;
    user.;
    user.na;
    user.id;
    unknownValue.;
    hiddenInBlock;
    ;
    return message + suffix + localCount + overlayOnly + innerHelper(1);
}

const counter = new Counter();
counter.;
counter.in;
const inline = { inlineAlpha: 1, inlineBeta() { return 2; } };
inline.;
const shape: LocalShape = { label: "x", size: 1, overlayField: true };
shape.;
shape.la;
const overlayTopMarker = 1;
overlayTopMarker;
