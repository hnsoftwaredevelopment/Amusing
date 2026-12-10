using System.Data.Common;

namespace Amusing.Mijn.Services;

public sealed partial class ChoirEnrollments
{
    private static async Task<ulong> ArchiveEnrollmentAsync(DbConnection connection, DbTransaction transaction,
        uint festival, uint group, CancellationToken ct)
    {
        await using var archive = Command(connection, transaction, """
            INSERT INTO mijn_herinschrijving_historie
              (festival_id,zanggroep_id,heringeschreven_op,inschrijving,nota,plaatsing)
            SELECT i.festival_id,i.zanggroep_id,UTC_TIMESTAMP(6),
              JSON_OBJECT('ingeschreven',CAST(i.ingeschreven AS CHAR),'afgehaakt',CAST(i.afgehaakt AS CHAR),
                'bevestigd',CAST(i.bevestigd AS CHAR),'betaald',CAST(i.betaald AS CHAR),'betaald_bedrag',i.betaald_bedrag,
                'aantal_deelnemers',i.aantal_deelnemers,'podiumsoort',i.podiumsoort,'wachtlijst',i.wachtlijst,
                'binnenoptredens',i.binnenoptredens,'buitenoptredens',i.buitenoptredens,
                'beschikbaar_van',CAST(i.beschikbaar_van AS CHAR),'beschikbaar_tot',CAST(i.beschikbaar_tot AS CHAR),
                'beschikbaarheid_eigen',i.beschikbaarheid_eigen,'wens_4',i.wens_4,
                'eerdere_herinschrijving',i.mijn_herinschrijving_id),
              n.gegevens,
              IF(w.festival_id IS NULL,NULL,JSON_OBJECT('beheerder_id',w.beheerder_id,
                'geplaatst_op',CAST(w.geplaatst_op AS CHAR),'betaalvanaf',CAST(w.betaalvanaf AS CHAR),
                'uiterste_betaaldatum',CAST(w.uiterste_betaaldatum AS CHAR),'verwerkt_op',CAST(w.verwerkt_op AS CHAR),
                'foutmelding',w.foutmelding))
            FROM ah_inschrijvingen i LEFT JOIN mijn_deelname_notas n USING(festival_id,zanggroep_id)
            LEFT JOIN mijn_wachtlijstplaatsingen w USING(festival_id,zanggroep_id)
            WHERE i.festival_id=@festival AND i.zanggroep_id=@group;
            SELECT LAST_INSERT_ID();
            """);
        Add(archive,"@festival",festival); Add(archive,"@group",group);
        var id = Convert.ToUInt64(await archive.ExecuteScalarAsync(ct));

        await using var supersede = Command(connection, transaction, """
            UPDATE mijn_inschrijfmail
            SET vervallen_op=UTC_TIMESTAMP(6), volgende_poging='9999-12-31 23:59:59'
            WHERE festival_id=@festival AND zanggroep_id=@group AND verzonden IS NULL AND vervallen_op IS NULL;
            DELETE FROM mijn_deelname_notas WHERE festival_id=@festival AND zanggroep_id=@group;
            DELETE FROM mijn_wachtlijstplaatsingen WHERE festival_id=@festival AND zanggroep_id=@group;
            """);
        Add(supersede,"@festival",festival); Add(supersede,"@group",group);
        await supersede.ExecuteNonQueryAsync(ct);
        return id;
    }
}
