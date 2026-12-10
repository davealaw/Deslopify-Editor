using System.Runtime.CompilerServices;

// The headless UI tests inspect view internals (the highlight layer) that no other
// assembly has any business touching.
[assembly: InternalsVisibleTo("Deslopify.App.Tests")]
