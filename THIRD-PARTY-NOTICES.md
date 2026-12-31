# 使っている他の人の部品（Third-party notices）

このプログラムとテストが使うNuGetパッケージの一覧です。版は`dotnet list package --include-transitive`の結果、ライセンス名と著作権表示は、各パッケージに入っている`.nuspec`ファイルの文をそのまま写しました。

## プログラムが使うもの

どのNuGetパッケージにも、ライセンスの全文は入っていません。`.nuspec`にライセンス名だけが書かれています。そこで、MITライセンスの全文を次に載せます。下で「MIT」とある部品には、それぞれの著作権表示とこの文が当てはまります。文は、.NETに付いている`LICENSE.TXT`の物で、物理エンジンに付いている`LICENSE`とも同じです。

### MITライセンスの全文（MIT License）

> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

### .NET（配る形にだけ入るもの）

`tools\package.ps1`が作るフォルダーには、.NETそのものが入ります。これには、ライセンスの全文が付いています。

- Microsoft.NETCore.App.Runtime.win-x64 10.0.16（`FacetStage.exe`などの始まりの部分（apphost）も、.NETの物です）
- Microsoft.WindowsDesktop.App.Runtime.win-x64 10.0.16

ライセンス: MIT
配布元: https://github.com/dotnet/dotnet

> Copyright (c) .NET Foundation and Contributors
>
> All rights reserved.

付いていた文は、同じフォルダーの`licenses`に、変えずに入れてあります。

| ファイル | 中身 |
|---|---|
| `dotnet-LICENSE.txt` | .NETのライセンス |
| `dotnet-THIRD-PARTY-NOTICES.txt` | .NETが使っている、ほかの方の部品とそのライセンス |
| `dotnet-windowsdesktop-LICENSE.txt` | 窓を出す部品（Windows Forms）のライセンス |
| `dotnet-library-LICENSE.txt` | .NETのSDKに付いている、Microsoftの条件（MICROSOFT .NET LIBRARY）。一部のファイル（Microsoft.DiaSymReader.Nativeなど）に当てはまるかもしれないため、念のために入れてあります |
| `physics-LICENSE.txt` | 下の物理エンジンのライセンス |

### Vortice.Windows

- Vortice.D3DCompiler 3.9.0
- Vortice.Direct3D12 3.9.0
- Vortice.DirectX 3.9.0
- Vortice.DXGI 3.9.0

ライセンス: MIT（`<license type="expression">MIT</license>`、https://licenses.nuget.org/MIT ）
配布元: https://github.com/amerkoleci/Vortice.Windows

> Copyright (c) Amer Koleci and Contributors

### Vortice.Mathematics 2.1.0

ライセンス: MIT（`<license type="expression">MIT</license>`、https://licenses.nuget.org/MIT ）
配布元: https://github.com/amerkoleci/Vortice.Mathematics

> Copyright (c) Amer Koleci and Contributors

### SharpGen.Runtime

- SharpGen.Runtime 2.4.2-beta
- SharpGen.Runtime.COM 2.4.2-beta

ライセンス: MIT（`<license type="expression">MIT</license>`、https://licenses.nuget.org/MIT ）
配布元: https://github.com/SharpGenTools/SharpGenTools

> (c) 2010-2017 Alexandre Mutel, 2017-2023 Jeremy Koritzinsky, 2023-2024 Amer Koleci

### StbImageSharp 2.30.16

ライセンス: UnlicenseとMITのどちらかを選べる（`<license type="expression">Unlicense OR MIT</license>`、https://licenses.nuget.org/Unlicense%20OR%20MIT ）
配布元: https://github.com/StbSharp/StbImageSharp

`.nuspec`に著作権表示はありません。作者の欄は次のとおりです。

> StbImageSharpTeam

### AMDの数学関数の係数（アークコサイン・アークサイン）

`src/FacetStage.Scene/MmdTrigonometry.cs`の`Acos`、`Asin`、`ArcRest`、`Split`は、AMDが公開している数学ライブラリの`acosf`・`asinf`の計算方法と係数（0.184161606965100694821398249421など4つと、割る方の2つ）を使って、C#で書いたものです。NuGetパッケージではなく、元のファイルも入っていません。

- 配布元: https://github.com/amd/aocl-libm-ose （AOCL-LibM v6.0.0）。同じ係数が`src/ref/acosf.c`にあります。
- ライセンス: BSD 3-Clause。著作権表示は`src/ref/acosf.c`の先頭のものです。

> Copyright (C) 2008-2022 Advanced Micro Devices, Inc. All rights reserved.
>
> Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:
>
> 1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.
> 2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.
> 3. Neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.
>
> THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

### 物理エンジン（mmd2gltf-cs-physics）

剛体とジョイントの計算です。`src/FacetStage.Physics/Engine`に入れてあります。`Core/Collision.cs`の2行のほかは変えていません。どのコミットか、変えた所、ファイルのハッシュは、そこの`SOURCE.md`にあります。ライセンスの全文は`src/FacetStage.Physics/Engine/LICENSE`です。
ライセンス: MIT

> Copyright (c) 2026 masaka1024

### Bullet Physics 2.75（ジョイントを解く順番）

`src/FacetStage.Physics/JointOrder.cs`は、Bullet 2.75の公開ソースにならって書いたものです。使っているのは、剛体のまとまりの作り方（`btUnionFind`）、触れそうな組の一覧の持ち方（`btHashedOverlappingPairCache`）、並べ替え（`btAlignedObjectArray`のquickSort）の考え方です。C#で書き直してあり、元のソフトウェアそのものではありません。

- 配布元: https://github.com/bulletphysics/bullet3 （コミット`49474da938b1a2ee7cdb61dd22a3c32fc3d0688d`、2.75）
- ライセンス: zlib

> Bullet Continuous Collision Detection and Physics Library
> Copyright (c) 2003-2006 Erwin Coumans  http://continuousphysics.com/Bullet/
>
> This software is provided 'as-is', without any express or implied warranty. In no event will the authors be held liable for any damages arising from the use of this software.
> Permission is granted to anyone to use this software for any purpose, including commercial applications, and to alter it and redistribute it freely, subject to the following restrictions:
>
> 1. The origin of this software must not be misrepresented; you must not claim that you wrote the original software. If you use this software in a product, an acknowledgment in the product documentation would be appreciated but is not required.
> 2. Altered source versions must be plainly marked as such, and must not be misrepresented as being the original software.
> 3. This notice may not be removed or altered from any source distribution.

## テストだけが使うもの

プログラムには入りません。

### MIT、「© Microsoft Corporation. All rights reserved.」

- Microsoft.ApplicationInsights 2.23.0
- Microsoft.Bcl.AsyncInterfaces 6.0.0（※）
- Microsoft.CodeCoverage 18.13.0
- Microsoft.NET.Test.Sdk 18.13.0
- Microsoft.Testing.Extensions.Telemetry 2.5.3
- Microsoft.Testing.Extensions.TrxReport.Abstractions 2.5.3
- Microsoft.Testing.Platform 2.5.3
- Microsoft.Testing.Platform.MSBuild 2.5.3
- Microsoft.TestPlatform.ObjectModel 18.13.0
- Microsoft.TestPlatform.TestHost 18.13.0
- Microsoft.Win32.Registry 5.0.0（※）
- System.Security.AccessControl 6.0.1（※）

※ パッケージの`LICENSE.TXT`にMITライセンスの全文があります。そこの著作権表示は「Copyright (c) .NET Foundation and Contributors」です。

### Apache-2.0、「Copyright (C) .NET Foundation」

- xunit.analyzers 2.4.0
- xunit.runner.visualstudio 4.0.2
- xunit.v3 4.0.4
- xunit.v3.assert 4.0.4
- xunit.v3.common 4.0.4
- xunit.v3.core.mtp-v2 4.0.4
- xunit.v3.extensibility.core 4.0.4
- xunit.v3.mtp-v2 4.0.4
- xunit.v3.runner.common 4.0.4
- xunit.v3.runner.inproc.console 4.0.4
