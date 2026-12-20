// A list of bank questions to tick (to add them to a quiz, to move or to delete them): "tick all on the page",
// the number of ticked questions, and no empty submits. Without JavaScript the form works as it is and the server answers.
(() => {
    'use strict';

    const form = document.querySelector('[data-bank-picker]');
    if (!form) {
        return;
    }

    // form.elements also holds the boxes outside the form that point to it with form="…" (the section page)
    const boxes = [...form.elements].filter(box => box.name === 'questionIds' && box.type === 'checkbox' && !box.disabled);
    const allRow = form.querySelector('[data-pick-all]');
    const all = allRow.querySelector('input');
    const count = form.querySelector('[data-pick-count]');
    const submits = form.querySelectorAll('button[type="submit"]');

    const update = () => {
        const ticked = boxes.filter(box => box.checked).length;
        count.textContent = ticked > 0 ? `(${ticked})` : '';
        submits.forEach(button => { button.disabled = ticked === 0; });
        all.checked = ticked > 0 && ticked === boxes.length;
        all.indeterminate = ticked > 0 && ticked < boxes.length;
    };

    allRow.hidden = boxes.length < 2;
    all.addEventListener('change', () => {
        boxes.forEach(box => { box.checked = all.checked; });
        update();
    });
    // A box outside the form does not bubble its change to the form
    boxes.forEach(box => box.addEventListener('change', update));
    // The browser may restore the ticks after going back
    window.addEventListener('pageshow', update);
    update();
})();
