// The contents of a course beside the page: in a long course the open page may be below the edge of the box.
(function () {
    "use strict";

    var box = document.getElementById("course-contents");
    var current = box && (box.querySelector("[aria-current]") || box.querySelector(".is-current"));
    if (!current) {
        return;
    }

    // Moves only the box, never the page
    function show() {
        var place = current.getBoundingClientRect();
        var frame = box.getBoundingClientRect();
        if (place.bottom > frame.bottom || place.top < frame.top) {
            box.scrollTop += place.top - frame.top - box.clientHeight / 2;
        }
    }

    show();
})();
