# How the client names its types at run time

**S:** the client's own bytes name every type that needs run-time type information, and reading them
is cheaper and stronger evidence than demangling strings: the name is stored where the compiler put
it, for a reason, and it is the same build that runs.

Two populations, and they do not overlap - which is the part that costs time if you assume they do.

## A type that needs `typeid` or `dynamic_cast` gets a getter

For each such type the compiler emits a small function whose body reaches the type's `TypeDescriptor`
and returns it. On x64 the descriptor is:

| Offset | Is |
|---|---|
| +0 | the `type_info` vftable |
| +8 | spare |
| +16 | the decorated type name, inline |

So a function containing `lea rax, [rip + disp]` whose target is such a descriptor **is** that type's
getter, and the descriptor's name is the type's own decorated name. The getter has no other job: it is
one line, and does not tell you what the type does.

The readable name comes from the decompiled body, because the decompiler demangled the descriptor's
name. Both sources have to agree on the class chain before the name is worth anything; the ones that
disagree are not written.

`Agents/docs/re/rtti.json` holds the result: every getter, its type, its descriptor, and whether the
two sources agreed. The bodies these cover are **local types** - lambdas, the targets of `typeid` -
because those are the ones a program needs at run time and has no vtable for.

## A class with virtual functions gets a vtable, and no getter

A polymorphic class needs no getter: its `TypeDescriptor` is reached from its vtable instead. The
vtable's entry at -8 is a Complete Object Locator, and the locator's field at +12 is the image-relative
address of the class's descriptor.

That is the second population, and it is where the names run out. Most of this client's vtables belong
to library code it links in rather than to the game: of the vtables the run lists, the overwhelming
majority are the bundled expression library and the standard library. What is left are the exception
hierarchy. A template's decorated name encodes its arguments in a grammar of its own, and a name read
out of it by guesswork is worse than no name - so a template reports its namespace only, and
`rtti.json` records no class name for it.

## What this route cannot do

It cannot take you from a type name to that type's code. The getters cover local types, which have no
vtable, so no getter leads to an implementation; and the vtables that do lead to implementations belong
mostly to libraries. Anything that names a game function has to come from reading the function, not
from its type information.

Two smaller limits worth knowing before spending time: a virtual address is not a file offset, so
reading the executable needs the PE section table; and a descriptor's own vtable is `type_info`'s, so
"every descriptor points at the same vtable" is a sign of a wrong assumption, not a discovery.
