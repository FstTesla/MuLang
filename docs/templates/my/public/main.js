export default {
    configureHljs: hljs => {
        hljs.registerLanguage('mulang', () => ({
            name: 'MuLang',
            aliases: ['mu', 'mulang-invalid', 'mulang-runtime-error'],
            keywords: {
                keyword: 'as break catch continue else finally for func has if is return throw try type var while',
                type: 'bool error float int number object primitive string unknown void',
                literal: 'false infty nan null true',
            },
            contains: [
                {
                    scope: 'string',
                    begin: '"',
                    end: '"',
                    illegal: '\\n',
                    contains: [
                        {
                            scope: 'char.escape',
                            match: /\\(?:["\\0abfnrtv]|u[0-9A-Fa-f]{4}|U[0-9A-Fa-f]{8})/,
                        },
                    ],
                },
                {
                    scope: 'number',
                    match: /\b(?:0[bB][01]+|0[oO][0-7]+|0[xX][0-9A-Fa-f]+|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?[fF]?)\b/,
                },
                {
                    scope: 'operator',
                    match: /\?\.\[|\?\.|\?\?|===|!==|==|!=|<=|>=|<<|>>|&&|\|\||[+\-*/%<>=!&^|~?$]/,
                },
            ],
        }));

        hljs.registerLanguage('muir', () => ({
            name: 'MuIR',
            keywords: {
                $pattern: /[\w-]+/,
                keyword: 'muir mode environment profile types type entry users user slots slot blocks block instructions ins term lifetime-regions lifetime-region exception-regions exception-region attributes attribute function end '
                    + 'expression program parameter local temporary mutable readonly open closed required optional region parent parent-part protected handler cleanup value checked',
                type: 'intrinsic nullable array object bool int float number string primitive error unknown void',
                literal: 'true false null none positive-infinity negative-infinity negative-zero nan',
                built_in: 'constant copy load-global store-global unary binary convert truthiness type-test is-null has-item length has-property create-array create-object get-item set-item remove-item get-property set-property remove-property get-element set-element remove-element-property provider-call user-call jump branch return throw resume '
                    + 'identity negate logical-not bitwise-not add subtract multiply divide remainder left-shift right-shift less-than less-than-or-equal greater-than greater-than-or-equal structural-equal structural-not-equal identity-equal identity-not-equal bitwise-and bitwise-xor bitwise-or',
            },
            contains: [
                hljs.HASH_COMMENT_MODE,
                {
                    scope: 'string',
                    begin: '"',
                    end: /"|$/,
                    contains: [
                        {
                            scope: 'char.escape',
                            match: /\\(?:["\\nrt]|u\{[0-9A-Fa-f]{1,6}\})/,
                        },
                    ],
                },
                {
                    scope: 'title.class',
                    match: /\bt[0-9]+\b/,
                },
                {
                    scope: 'variable',
                    match: /%[0-9]+\b/,
                },
                {
                    scope: 'symbol',
                    match: /\b(?:bb|lr|er)[0-9]+\b/,
                },
                {
                    scope: 'number',
                    match: /-?\b[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\b/,
                },
            ],
        }));
    },
};
