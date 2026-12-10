# Third-party code / Código de terceros

| Componente | Dónde se usa | Licencia |
|---|---|---|
| [vicerpf](https://github.com/0x000NULL/vicerpf) (Ethan Aldrich): formato RPF9, escritura de RPF9, lectura de modelos, tablas de texto, cargador de mods `vicerpf_mods` | `Core/Rpf9.cs`, `Core/Rpf9Write.cs`, `Core/Model.cs`, `Core/TextTable.cs`, `Core/Ttpf.cs`, `Core/PsoEdit.cs`, `Core/Awc.cs`, `Core/AwcImport.cs`, `Loader/openvi_mods.cpp` | MIT |
| bcpack-rs (Ahmet Dedeler): decodificador BCPack, distribución de mips y *tiling* Gfx10 | `Core/BcPack.cs`, `Core/Ttpf.cs`, `Core/bcpack/*.json` | MIT o Apache-2.0 (`Core/bcpack/LICENSE-bcpack-rs.txt`) |
| silicon-rans (Microsoft Corporation): tablas rANS | `Core/BcPackTables.cs`, `Core/bcpack/*.json` | MIT |
| ViceViewerVI (rpfexplorer): lector de PSO/PSIN y RBF | `Core/VVPso.cs`, `Core/VVRbf.cs` | MIT |
| [MinHook](https://github.com/TsudaKageyu/minhook) v1.3.3 (Tsuda Kageyu) | `Loader/minhook/` | BSD-2-Clause (`Loader/minhook/LICENSE.txt`) |
| [Concentus](https://github.com/lostromb/concentus) (NuGet): decodificador Opus | dependencia | BSD-3-Clause |
