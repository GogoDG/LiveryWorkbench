# Livery Workbench

A new C# / WPF utility focused on creating vehicle livery YFT files directly from PNG.

## Build

On a Windows x64 computer, install the .NET 8 SDK (or a compatible newer SDK with the .NET 8 runtime for tests). Extract the project and run Build.cmd. It runs the small console test suite and then publishes a self-contained executable at publish\LiveryWorkbench.exe. No external conversion utility or DLL is needed. The first publish may need internet access for Microsoft runtime packs.

## Generate a livery

1. Register YFT: select an existing livery fragment for the vehicle and give the template a label (for example gbascanelli). A copy is stored in %LOCALAPPDATA%\LiveryWorkbench\Templates. You only need to register each template once. Use Open once if you don't want to store it.
2. Select the vehicle template from the dropdown.
3. Choose PNG (or matching DDS). For fidelity, use a PNG matching the displayed texture size. The optional resize checkbox explicitly allows rescaling mismatched PNGs; this doesn't change the UV mapping.
4. Type the output name (for instance sultan_liv_8.yft), choose where to save, and click Create YFT.
5. Add the generated YFT to the vehicle's appropriate archive using your existing modding workflow and test it in-game.

The program creates the output using the original geometry, materials and resource header, replacing the compressed texture bytes. By default, **Match embedded texture name to output YFT** also updates the texture name and its one-item dictionary hash to match the final output basename (without .yft or .dds). It retains the template's dimensions and mipmap count, encodes PNG to DXT5 (BC3) with transparency and generated mips, and optionally writes the corresponding DDS as a sidecar. You may export the template's original DDS too. The PNG/DDS input name does not matter. Name synchronization preserves existing shader/object pointers and updates only the embedded texture name and hash; unrelated drawable, fragment and normal-map names remain unchanged. The name must fit in the verified existing allocation and use ASCII letters, digits, underscores or hyphens. When a dictionary/hash/pointer relationship or capacity is not recognized the app rejects synchronization before encoding; uncheck the option to preserve the original internal texture name. No relocating or growing resource blocks. Existing output files will not be overwritten. Template copies can be removed from the local library without changing the original YFT.

## Scope and compatibility

This initial release targets legacy PC RSC7 version 162 **single embedded DXT5 texture** livery layout. It validates structure, pointer ranges, texture parameters and zero graphics padding, and refuses unrecognized layouts instead of guessing. It does not import or alter general-purpose YTD/YDD/YDR/YPT files, multi-texture fragments, Gen9 resources, or textures in other formats. It does not build arbitrary vehicle geometry from nothing; a same-vehicle YFT template is needed because UV mapping and shader/geometry data differ by vehicle.

The built-in BC3 encoder is a simple implementation. Fine gradients and alpha may differ from other DDS compressors. Existing DDS input is supported if its format, dimensions and mip count match exactly. PNG preview shows the input image, not the compressed output.

## Verification

The source includes tests for page flags, BC3 blocks, DDS headers, DDS round-trip, known name hashes, synthetic name synchronization and oversized-name rejection; optionally run a YFT round-trip with your own files:

    dotnet run --project Tests/Tests.csproj -- "C:\path\to\example.yft"

The authoring environment had no .NET SDK or Windows runtime. C# compilation, automated C# tests, UI operation and in-game behavior have not been independently verified here. Separate Python binary-layout and replacement tests on the three samples were performed, including checking exact changed byte ranges for name/hash updates.

## Format references

- CodeWalker resource texture layout: https://github.com/dexyfex/CodeWalker/blob/master/CodeWalker.Core/GameFiles/Resources/Texture.cs
- CodeWalker RSC7 page flag layout: https://github.com/dexyfex/CodeWalker/blob/master/CodeWalker.Core/GameFiles/RpfFile.cs

These publicly documented structural facts inform the independent narrow parser; no source code has been copied.
