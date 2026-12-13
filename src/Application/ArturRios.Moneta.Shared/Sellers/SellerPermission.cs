namespace ArturRios.Moneta.Shared.Sellers;

/// <summary>What a member asks to do in a seller, as the rows of System Requirements Document §7 name it.</summary>
public enum SellerPermission
{
    /// <summary>Read anything in the seller but secrets: every role.</summary>
    Read,

    /// <summary>Invite, change and remove members: Owners.</summary>
    ManageMembers
}
