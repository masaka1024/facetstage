namespace FacetStage.Formats;

/// <summary>One data object of a .x file, such as "Mesh name { ... }".</summary>
internal sealed class XObject(string type, string name)
{
    private List<XObject>? _children;

    public string Type { get; } = type;
    public string Name { get; } = name;

    /// <summary>Numbers and strings in file order; the separators are dropped. Null when there are none.</summary>
    public List<XItem>? Items { get; set; }

    public IReadOnlyList<XObject> Children => _children ?? (IReadOnlyList<XObject>)[];

    /// <summary>Set for a "{ name }" reference; such an object has no content.</summary>
    public bool IsReference { get; init; }

    /// <summary>The first word of a reference with several, which used to be all that counted.</summary>
    public string? FirstWord { get; init; }

    /// <summary>Exporters disagree on the case of type names (TextureFilename, TextureFileName).</summary>
    public bool Is(string type) => Type.Equals(type, StringComparison.OrdinalIgnoreCase);

    public void Add(XObject child) => (_children ??= []).Add(child);

    public XObject? Child(string type) => _children?.Find(child => child.Is(type));
}

/// <summary>
/// Parses the tokens of a .x file into a tree of the data objects that this program uses. Templates are skipped, and so are
/// objects of other types, whatever they hold; only the materials in them can still be referred to.
/// </summary>
internal sealed class XDocument
{
    private const int MaxDepth = 64;

    /// <summary>Far more than any real file has, and still only some hundred megabytes.</summary>
    private const int MaxItems = 40_000_000;
    private const int MaxObjects = 1_000_000;

    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "Frame", "FrameTransformMatrix", "Mesh", "MeshNormals", "MeshTextureCoords", "MeshVertexColors", "MeshMaterialList", "Material", "TextureFilename",
    };

    private static readonly int LongestType = Known.Max(type => type.Length);

    private int _items;
    private int _objects;

    private XDocument(XTokens tokens)
    {
        Tokens = tokens;
        ReadBody(Root, 0);
    }

    public XObject Root { get; } = new("", "");

    /// <summary>To read the items of the objects.</summary>
    public XTokens Tokens { get; }

    /// <summary>The first one of every name, wherever it is.</summary>
    public Dictionary<string, XObject> Materials { get; } = [];

    public static XDocument Parse(XTokens tokens) => new(tokens);

    private void ReadBody(XObject parent, int depth)
    {
        CheckDepth(depth);

        // Words seen since the last "{" or value: a type name, maybe followed by an object name of one word or more.
        XItem? type = null, name = null;
        XItem nameEnd = default;
        while (true)
        {
            var token = Tokens.Next();

            // Words that no "{" follows would silently shift the values after them.
            if (type is { } lost && token is (XToken.End or XToken.Close or XToken.Text))
            {
                throw XTokens.Error($"「{Tokens.Short(lost)}」は読めない書き方です");
            }

            if (token == XToken.End)
            {
                if (depth > 0)
                {
                    throw XTokens.Error($"「{parent.Type}」が閉じないままファイルが終わっています");
                }

                return;
            }

            if (token == XToken.Close)
            {
                if (depth == 0)
                {
                    throw XTokens.Error("対応しない「}」があります");
                }

                return;
            }

            if (token == XToken.Open)
            {
                if (type is null)
                {
                    parent.Add(ReadReference());
                }
                else
                {
                    Open(parent, type.Value, name, nameEnd, depth);
                    (type, name) = (null, null);
                }
            }
            else if (type is not null)
            {
                name ??= Tokens.Item; // it may start with a digit
                nameEnd = Tokens.Item;
            }
            else if (token == XToken.Name)
            {
                type = Tokens.Item;
            }
            else
            {
                if (++_items > MaxItems)
                {
                    throw XTokens.Error("値が多すぎます");
                }

                (parent.Items ??= []).Add(Tokens.Item);
            }
        }
    }

    private void Open(XObject parent, XItem type, XItem? firstOfName, XItem endOfName, int depth)
    {
        var name = firstOfName is { } first
            ? Tokens.Name(first, endOfName) ?? throw XTokens.Error($"「{Tokens.Short(type)} {Tokens.Short(first)}」の後に「{{」がありません")
            : "";
        if (IsTemplate(type))
        {
            Tokens.SkipTemplate();
        }
        else if (KnownType(type) is { } known)
        {
            var child = Create(known, name);
            ReadBody(child, depth + 1);
            parent.Add(child);
        }
        else
        {
            Skip(depth + 1);
        }
    }

    /// <summary>Goes to the end of an object about which nothing is known but its braces.</summary>
    private void Skip(int depth)
    {
        CheckDepth(depth);
        XItem? type = null, name = null;
        XItem nameEnd = default;
        while (true)
        {
            var token = Tokens.Next();
            switch (token)
            {
                case XToken.End:
                    throw XTokens.Error("オブジェクトが閉じないままファイルが終わっています");
                case XToken.Close:
                    return;
                case XToken.Name when type is null:
                    type = Tokens.Item;
                    continue;
                case XToken.Name or XToken.Number when type is not null:
                    name ??= Tokens.Item;
                    nameEnd = Tokens.Item;
                    continue;
                case XToken.Open when type is { } word && KnownType(word) == "Material" && name is { } first && Tokens.Name(first, nameEnd) is { } full:
                    ReadBody(Create("Material", full), depth + 1);
                    break;
                case XToken.Open:
                    Skip(depth + 1);
                    break;
            }

            (type, name) = (null, null);
        }
    }

    /// <summary>What follows the "{" of a reference: a name, and maybe a GUID or more words.</summary>
    private XObject ReadReference()
    {
        CountObject();
        if (Tokens.Next() is XToken.Close or XToken.End)
        {
            throw XTokens.Error("参照の書き方が不正です");
        }

        var (first, last) = (Tokens.Item, Tokens.Item);
        var hasOnlyWords = true;
        for (var token = Tokens.Next(); token != XToken.Close; token = Tokens.Next())
        {
            if (token == XToken.End)
            {
                throw XTokens.Error("参照の書き方が不正です");
            }

            hasOnlyWords &= token is XToken.Name or XToken.Number;
            last = Tokens.Item;
        }

        var word = Tokens.Text(first);
        return new XObject("", (hasOnlyWords && first != last ? Tokens.Name(first, last) : null) ?? word) { IsReference = true, FirstWord = word };
    }

    private XObject Create(string type, string name)
    {
        CountObject();
        var created = new XObject(type, name);
        if (type == "Material" && name.Length > 0)
        {
            Materials.TryAdd(name, created);
        }

        return created;
    }

    private void CountObject()
    {
        if (++_objects > MaxObjects)
        {
            throw XTokens.Error("オブジェクトが多すぎます");
        }
    }

    private static void CheckDepth(int depth)
    {
        if (depth > MaxDepth)
        {
            throw XTokens.Error("入れ子が深すぎます");
        }
    }

    private bool IsTemplate(XItem type) => type.Length <= LongestType && Tokens.Text(type).Equals("template", StringComparison.OrdinalIgnoreCase);

    /// <summary>The type as this program writes it; null when it is not used.</summary>
    private string? KnownType(XItem type) => type.Length <= LongestType && Known.TryGetValue(Tokens.Text(type), out var known) ? known : null;
}
