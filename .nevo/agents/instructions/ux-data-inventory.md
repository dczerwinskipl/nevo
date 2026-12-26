### Find the available data

Do this before the first mock, without the owner, from evidence. It says what a screen could show; it does not decide what the screen will show.

1. Find what exists today: the screens of this area, the API of its modules (endpoints, queries, commands, events) and who may call them. Read the
   contract and the handler, not only the names. Ask the running application when you can.
2. Write "Available data" in the screen data document, grouped by what the user would call it and not by endpoint. For each: the meaning, the
   source with its place in the code, the usual and the extreme values, who may see it, and how fresh it is.
3. Write down what the user can **do** today in the same way: the action, its refusals, whether it can be undone.
4. Name what looks available and is not: a field nobody fills, a list without paging or filter, a value only another module has, a right that is
   missing.
5. Keep apart what you saw, what you conclude and what you do not know. An endpoint that exists is not a reason to show its data.

When the feature has no API yet, say so and list the rules and data of the domain that are already decided.
