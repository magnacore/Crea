/*
 * crea.js  The little JavaScript Crea's pages need once they are shown (from liferea's htmlview.js).
 * Everything else is rendered by Crea before the page is loaded.
 *
 * This program is free software; you can redistribute it and/or modify it under the terms of the
 * GNU General Public License as published by the Free Software Foundation; either version 2 of
 * the License, or (at your option) any later version.
 */
(function () {
    'use strict';

    // Choosing another recording or video plays it.
    function connectChooser(containerId, mediaSelector) {
        const container = document.getElementById(containerId);
        const select = container ? container.querySelector('select') : null;
        if (!select) {
            return;
        }

        select.addEventListener('change', function () {
            const media = container.querySelector(mediaSelector);
            media.src = select.options[select.selectedIndex].value;
            media.play();
        });
    }

    // Scraped content often has thumbnails stretched to the window: never show an image larger
    // than it is.
    function shrinkImages() {
        document.querySelectorAll('img').forEach(function (img) {
            img.addEventListener('load', function () {
                if (img.naturalWidth < img.width || img.naturalHeight < img.height) {
                    img.width = img.naturalWidth;
                    img.height = img.naturalHeight;
                }
            });
        });
    }

    // The data a page was rendered from, for user scripts.
    function pageData() {
        const element = document.getElementById('crea-data');
        try {
            return element ? JSON.parse(element.textContent) : null;
        } catch (e) {
            return null;
        }
    }

    // liferea's post-rendering hooks from user.js.
    function runUserHook() {
        const kind = document.body.dataset.kind;
        const hook = kind === 'item' ? window.hookPostItemRendering : kind === 'node' ? window.hookPostNodeRendering : null;
        if (typeof hook === 'function') {
            try {
                hook(pageData());
            } catch (e) {
                console.error('user.js hook failed', e);
            }
        }
    }

    function start() {
        connectChooser('enclosureVideo', 'video');
        connectChooser('enclosureAudio', 'audio');
        shrinkImages();
        runUserHook();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', start);
    } else {
        start();
    }
})();
