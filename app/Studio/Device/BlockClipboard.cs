namespace Gp200.Replica;

/// <summary>One block kept by "Copiar bloque": its module, effect code, on/off and the 15 parameter values (a private copy).</summary>
internal sealed record BlockClip(int Module, uint Code, string Name, bool Enabled, float[] Parameters);

/// <summary>What a copy or a paste did. <see cref="Done"/> false = nothing was copied / changed; <see cref="Message"/> says so for the status line.</summary>
internal readonly record struct BlockResult(bool Done, string Message, bool ModelChanged = false);

/// <summary>
/// Block copy / paste (odd/tasks/live-studio-ideas.md S5): an in-memory clipboard for one block. A paste is never a write of its own: it hands
/// ONE mutation to the edit path the caller gives it (the editor's <c>Edit</c>, which is what a hand change of the model and of the
/// parameters goes through: live queue or local copy, history, unsaved changes), using the app's own
/// <see cref="PresetDocument.SetAlgorithm"/> and <see cref="PresetDocument.SetEffect"/>. Refusals call nothing.
/// </summary>
internal sealed class BlockClipboard
{
    /// <summary>What was copied, or null.</summary>
    internal BlockClip? Clip { get; private set; }

    /// <summary>Puts a clip in directly (tests).</summary>
    internal void Set(BlockClip? clip) => Clip = clip;

    /// <summary>
    /// "FX Lab" / "Drop Tune" / "NAM" when the effect is one the app never copies or overwrites here (the codes the gateway never assigns and the
    /// concert copy refuses, plus a custom NAM, which the pedal holds by slot); null for every other model.
    /// </summary>
    internal static string? Unsupported(int module, uint code, Catalog catalog)
    {
        if (code >> 24 == 0xeb) return "FX Lab";
        if (code is 0x0400f084 or 0xe9000020) return "Drop Tune";
        if ((code & 0xffff0000) == 0xea0b0000) return "NAM";
        if (catalog.IsMx42 && module is >= 0 and < 11 && catalog.Identity(module, code) is { Known: true, IsNone: false, EffectiveFamily: 11 }) return "NAM";
        return null;
    }

    /// <summary>Keeps <paramref name="effect"/> as the clip; a refusal leaves whatever was copied before untouched.</summary>
    internal BlockResult Copy(Effect effect, Catalog catalog)
    {
        string block = PresetDocument.Modules[effect.Module];
        if (Unsupported(effect.Module, effect.Code, catalog) is not null)
            return new(false, string.Format(MacText.T("El bloque {0} usa un efecto FX Lab, Drop Tune o NAM propio: no se copia. No se copió nada."), block));
        if (catalog.Find(effect.Module, effect.Code) is not { } algorithm)
            return new(false, string.Format(MacText.T("El modelo 0x{0} del bloque {1} no existe en el catálogo de este preset. No se copió nada."), effect.Code.ToString("x8"), block));
        if (effect.Parameters.Length != 15)
            return new(false, string.Format(MacText.T("El bloque {0} no tiene 15 parámetros. No se copió nada."), block));
        Clip = new BlockClip(effect.Module, effect.Code, algorithm.Name.Trim(), effect.Enabled, [.. effect.Parameters]);
        return new(true, string.Format(MacText.T("Bloque {0} copiado: {1}. Pégalo en el mismo bloque de este u otro preset."), block, Clip.Name));
    }

    /// <summary>
    /// Puts the clip on <paramref name="target"/> (the block as it is now): model when it differs, then the parameters and on/off, as ONE call to
    /// <paramref name="edit"/>. <paramref name="locked"/> = models the detected firmware does not let the user pick.
    /// </summary>
    internal BlockResult Paste(Effect target, Catalog catalog, Func<AlgorithmInfo, bool>? locked, Action<Action<PresetDocument>> edit)
    {
        if (Clip is not { } clip)
            return new(false, MacText.T("No hay ningún bloque copiado: usa «Copiar bloque» primero. No se cambió nada."));
        string copiedBlock = PresetDocument.Modules[clip.Module], targetBlock = PresetDocument.Modules[target.Module];
        if (target.Module != clip.Module)
            return new(false, string.Format(MacText.T("Copiaste un bloque {0} y este es un bloque {1}: solo se pega en el mismo tipo de bloque. No se cambió nada."), copiedBlock, targetBlock));
        if (Unsupported(target.Module, target.Code, catalog) is not null)
            return new(false, string.Format(MacText.T("El bloque {0} de destino usa un efecto FX Lab, Drop Tune o NAM propio: no se sobrescribe. No se cambió nada."), targetBlock));
        if (catalog.Find(clip.Module, clip.Code) is not { } algorithm)
            return new(false, string.Format(MacText.T("El modelo «{0}» no existe en el catálogo de este preset. No se cambió nada."), clip.Name));
        if (!algorithm.ParametersKnown)
            return new(false, string.Format(MacText.T("No se conocen los parámetros de «{0}» en este firmware. No se cambió nada."), algorithm.Name.Trim()));
        bool modelChanged = target.Code != clip.Code;
        if (modelChanged && locked?.Invoke(algorithm) == true)
            return new(false, string.Format(MacText.T("«{0}» no está verificado en este firmware: no se puede poner en el bloque. No se cambió nada."), algorithm.Name.Trim()));
        if (!modelChanged && target.Enabled == clip.Enabled && SameBits(target.Parameters, clip.Parameters))
            return new(false, string.Format(MacText.T("El bloque {0} ya tiene esos valores. No se cambió nada."), targetBlock));
        int module = clip.Module;
        edit(document =>
        {
            if (document.GetEffect(module).Code != clip.Code) document.SetAlgorithm(module, algorithm);
            document.SetEffect(module, clip.Enabled, clip.Parameters);
        });
        return new(true, string.Format(MacText.T("Bloque {0} pegado: {1}. Puedes deshacerlo."), targetBlock, clip.Name), modelChanged);
    }

    static bool SameBits(float[] a, float[] b) =>
        a.Length == b.Length && a.Zip(b).All(pair => BitConverter.SingleToInt32Bits(pair.First) == BitConverter.SingleToInt32Bits(pair.Second));
}
