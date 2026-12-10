namespace Deslopify.App.ViewModels;

/// <summary>One category's part of the score, from 0 to 1.</summary>
public sealed record CategoryShare(string Category, double Share);
