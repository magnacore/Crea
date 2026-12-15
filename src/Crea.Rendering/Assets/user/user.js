// Your own JavaScript for Crea's item and feed pages. Crea copied this file into its configuration
// folder; edit it there.
//
// Crea renders pages before showing them, so liferea's hookPreItemRendering and
// hookPreNodeRendering hooks are not called. The post-rendering hooks are: they receive the data
// the page was rendered from (the item or node in liferea's JSON format).

window.hookPostItemRendering = (item) => {
    // Change the item page as you like.
};

window.hookPostNodeRendering = (node) => {
    // Change the feed page as you like.
};
