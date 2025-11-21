using Capa_Negocio;
using Capa_Negocio.Entidades;
using Capa_Negocio.Funciones;
using RestSharp;
using System.Data;
using System.Net;
using Newtonsoft.Json;

Console.WriteLine("Iniciando proceso de facturación...");

var fecha = "30-11-2025"; //DateTime.Now;
Console.WriteLine($"Fecha Facturación:{fecha}");
ProcesarInteresesEIngresos();

void ProcesarInteresesEIngresos()
{
    FacturacionBO facturacion = new FacturacionBO();
    FuncionesBO funciones = new FuncionesBO();
    RegistroLog registroLog = new RegistroLog();
    EnviarMail enviar_mail = new EnviarMail();

    try
    {
        int? numero_cuota = 0;
        string numContrato = string.Empty;
        string numero_contrato = string.Empty;
        int totalInteresesPorDevengar = 0;
        int totalIngresosDiferidos = 0;
        int totalDoctosEnviadosOK = 0;
        int totalDoctosConErrorAlEnviar = 0;

        DataTable dtInteresesPorDevengar = facturacion.getInteresesPorDevengar(DateTime.Parse(fecha));
        DataTable dtIngresosDiferidos = facturacion.getIngresosDiferidos(DateTime.Parse(fecha));

        /*REGISTRA EN TABLA DE LOG EL COMIENZO DE LA FACTURACION*/
        totalInteresesPorDevengar = dtInteresesPorDevengar.Rows.Count;
        totalIngresosDiferidos = dtIngresosDiferidos.Rows.Count;
        int totalIntereses_Ingresos = totalInteresesPorDevengar + totalIngresosDiferidos;
        LogHelper.WriteLog("Comienza proceso de facturacion de intereses e ingresos con estado envio igual a 1");
        registroLog.mensaje = "Comienza proceso de facturacion de intereses e ingresos con estado envio igual a 1";
        registroLog.total_documentos = totalIntereses_Ingresos;
        registroLog.documentos_enviados = 0;
        registroLog.documentos_con_error = 0;
        bool comiezoFacturacion = facturacion.insertaRegistroDeLogs(registroLog);

        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var client = new RestClient("https://sistema.dtemite.cl/sistema/Backend/WsMaster/ApiIntegracionController.php/Api/Documento");
        //client.Options.MaxTimeout = 3000;

        string respuestaJsonDTEmite = string.Empty;
        var respuestaApi = new RestRequest();

        /****************************INTERESES POR DEVENGAR****************************/
        for (int i = 0; i < dtInteresesPorDevengar.Rows.Count; i++)
        {
            try
            {
                LogHelper.WriteLog("Entra en for de Intereses por Devengar");
                LogHelper.WriteLog("Cantidad de filas : " + dtInteresesPorDevengar.Rows.Count);

                int codigoSII = 0;
                string tipoDocumento = string.Empty;

                string tipoIngreso = dtInteresesPorDevengar.Rows[i]["TIPO_INGRESO"]?.ToString() ?? "";

                numContrato = dtInteresesPorDevengar.Rows[i]["NUM_CONTRATO"]?.ToString() ?? "";
                if (tipoIngreso == "Venta Nicho Upgrade")
                {
                    numero_contrato = numContrato.Substring(0, numContrato.Length - 3);
                }
                else
                {
                    numero_contrato = numContrato;
                }
                string numComprobante = dtInteresesPorDevengar.Rows[i]["NUM_COMPROBANTE"]?.ToString() ?? "";
                DateTime fechaIngreso = Convert.ToDateTime(dtInteresesPorDevengar.Rows[i]["FECHA_INGRESO"].ToString());
                DateTime fechaPrimerVcto = Convert.ToDateTime(dtInteresesPorDevengar.Rows[i]["FECHA_VCTO"].ToString());

                var valorMontoFac = dtInteresesPorDevengar.Rows[i]["INTERES"];
                decimal? montoFacturar = valorMontoFac == DBNull.Value || string.IsNullOrWhiteSpace(valorMontoFac?.ToString()) ? null : Convert.ToDecimal(valorMontoFac);

                string nombre = dtInteresesPorDevengar.Rows[i]["NOMBRE_CLIENTE"]?.ToString() ?? "";
                string apellidos = dtInteresesPorDevengar.Rows[i]["APELLIDOS_CLIENTE"]?.ToString() ?? "";
                string rut = dtInteresesPorDevengar.Rows[i]["RUT"]?.ToString() ?? "";

                var numCuota = dtInteresesPorDevengar.Rows[i]["NUMERO_CUOTA"];
                numero_cuota = numCuota == DBNull.Value || string.IsNullOrWhiteSpace(numCuota?.ToString()) ? (int?)null : Convert.ToInt32(numCuota);

                var td = retornaTipoDocumento(tipoIngreso!);
                codigoSII = td.codigoSII;
                tipoDocumento = td.documentoSII;

                LogHelper.WriteLog("Tipo de Ingreso : " + tipoIngreso);
                LogHelper.WriteLog("Codigo SII - Tipo Documento : " + tipoDocumento);

                //si rut viene con puntos se quitan 
                rut = rut.Replace(".", "").Trim();
                //si no contiene puntos ni guion, se debe formatear
                if (rut.Contains("-")) { }
                else
                {
                    rut = rut + "-" + funciones.getDigitoVerificador(rut).ToString();
                    //rut = funciones.formatearRut(rut);
                }

                string direccionCompleta = dtInteresesPorDevengar.Rows[i]["DIRECCION_COMPLETA"]?.ToString() ?? "";
                string telefono1 = dtInteresesPorDevengar.Rows[i]["TELEFONO1"]?.ToString() ?? "";
                string telefono2 = dtInteresesPorDevengar.Rows[i]["TELEFONO2"]?.ToString() ?? "";
                string email = dtInteresesPorDevengar.Rows[i]["EMAIL"]?.ToString() ?? "";

                string nombreCompleto = nombre + " " + apellidos;
                //monto neto SII 34: 0 - SII 33: base imponible sin iva
                decimal montoNeto = 0;
                int iva = 0;
                decimal ivaDecimal = 0;
                decimal montoExento = 0;
                decimal montoTotal = 0;

                if (codigoSII == 34)
                {
                    montoNeto = 0;
                    montoExento = montoFacturar ?? 0;
                    montoTotal = montoFacturar ?? 0;
                }
                else if (codigoSII == 33)
                {
                    montoNeto = montoFacturar ?? 0;
                    ivaDecimal = montoNeto * 0.19m; //m --> es decimal, indica que 0.19m es decimal
                    iva = (int)Math.Round(ivaDecimal, 0);
                    montoExento = 0;
                    montoTotal = montoNeto + iva;
                }

                respuestaJsonDTEmite = armarJson(1, codigoSII, rut, nombreCompleto, direccionCompleta, "", montoNeto, iva, montoExento, montoTotal, 1,
                                                    fechaPrimerVcto, numContrato, tipoIngreso, fechaIngreso);

                DataTable respuesta_Api = ConsumirApiDTEMite(respuestaJsonDTEmite);

                bool insertOK = false;
                bool esError = respuesta_Api.Columns.Contains("Mensaje") && respuesta_Api.Columns.Contains("Status");
                bool actualizaOK = false;

                EstadoEnvioFacturacion estadoEnvioFacturacion = new EstadoEnvioFacturacion();
                estadoEnvioFacturacion.num_contrato = numContrato;

                if (esError)
                {
                    totalDoctosConErrorAlEnviar++;
                    ResultadoFacturacionDTO resultadoFacturacionDTO = new ResultadoFacturacionDTO();
                    resultadoFacturacionDTO.numero_contrato = numero_contrato;  //numContrato;
                    resultadoFacturacionDTO.status = respuesta_Api.Rows[0]["Status"].ToString();
                    resultadoFacturacionDTO.mensaje = respuesta_Api.Rows[0]["Mensaje"].ToString();
                    resultadoFacturacionDTO.fecha = DateTime.Now;
                    insertOK = facturacion.insertResultadoFacturacionBoletaFactura(resultadoFacturacionDTO);

                    LogHelper.WriteLog("Respuesta Api DTEmite : status - " + respuesta_Api.Rows[0]["Status"].ToString() + " mensaje - " + respuesta_Api.Rows[0]["Mensaje"].ToString());

                    /*AQUI ACTUALIZO EL CONTRATO*/
                    estadoEnvioFacturacion.estado_envio = 1;
                    estadoEnvioFacturacion.num_folio = 0;
                    estadoEnvioFacturacion.num_cuota = numero_cuota;
                    actualizaOK = facturacion.actualizaResultadoFacturacionInteresDev(estadoEnvioFacturacion);

                    if (insertOK == false) { }
                }
                else
                {
                    totalDoctosEnviadosOK++;
                    /*INSERTO UN REGISTRO EN TABLA DE RESULTADO FACTURACION PARA LOS CASOS QUE FALLARON EN EL 
                     PRIMER ENVIO
                     */
                    ResultadoFacturacionDTO resultadoFacturacionDTO = new ResultadoFacturacionDTO();
                    resultadoFacturacionDTO.numero_contrato = numContrato;
                    resultadoFacturacionDTO.status = "";
                    resultadoFacturacionDTO.mensaje = "";
                    resultadoFacturacionDTO.fecha = DateTime.Now;
                    insertOK = facturacion.insertResultadoFacturacionBoletaFactura(resultadoFacturacionDTO);

                    foreach (DataRow dtRow in respuesta_Api.Rows)
                    {
                        int folio = int.Parse(dtRow["Folio"].ToString());
                        string linkPdf = dtRow["LinkPDF"].ToString();
                        string linkPDFCedible = dtRow["LinkPDFCedible"].ToString();
                        int ultimoID = 0;

                        LogHelper.WriteLog("Respuesta Api DTEmite OK : folio - " + int.Parse(dtRow["Folio"].ToString()) + " linkPdf - " + dtRow["LinkPDF"].ToString());

                        BoletaFacturaDTO boletaFacturaDTO = new BoletaFacturaDTO();
                        boletaFacturaDTO.rut_cliente = rut;
                        boletaFacturaDTO.nombre_cliente = nombreCompleto;
                        boletaFacturaDTO.numero_folio = folio;
                        boletaFacturaDTO.numero_contrato = numContrato;
                        boletaFacturaDTO.numero_comprobante = numComprobante;
                        boletaFacturaDTO.fecha_contrato = fechaIngreso;
                        boletaFacturaDTO.fecha_emision = DateTime.Now;
                        boletaFacturaDTO.usuario = "Sistemas";
                        boletaFacturaDTO.tipo_documento = tipoDocumento;
                        boletaFacturaDTO.tipo_contrato = tipoIngreso;
                        boletaFacturaDTO.monto = (int)montoTotal;
                        boletaFacturaDTO.exento = (int)montoExento;
                        boletaFacturaDTO.neto = (int)montoNeto;
                        boletaFacturaDTO.iva = iva;
                        boletaFacturaDTO.link_documento = linkPdf;
                        boletaFacturaDTO.folio_referencia = folio;
                        boletaFacturaDTO.razon_referencia = "";
                        boletaFacturaDTO.correo_cliente = email;
                        //AQUI VER QUE TELEFONO DEJAR 
                        long telefono_1 = 0;
                        if (telefono1 == string.Empty)
                        {
                            telefono_1 = 0;
                        }
                        else
                        {
                            telefono_1 = long.Parse(telefono1);
                        }

                        boletaFacturaDTO.telefono_cliente = telefono_1;
                        //comentado porq esta apuntando a producción
                        ultimoID = facturacion.insertDatosFacturacionBoletaFactura(boletaFacturaDTO);

                        if (ultimoID > 0)
                        {
                            /*AQUI ACTUALIZO EL CONTRATO*/
                            estadoEnvioFacturacion.num_contrato = numero_contrato;
                            estadoEnvioFacturacion.estado_envio = 2;
                            estadoEnvioFacturacion.num_folio = folio;
                            estadoEnvioFacturacion.num_cuota = numero_cuota;
                            actualizaOK = facturacion.actualizaResultadoFacturacionInteresDev(estadoEnvioFacturacion);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                totalDoctosConErrorAlEnviar++;

                registroLog.mensaje = $"Error en contrato {numContrato}: {ex.Message}";
                LogHelper.WriteLog("Entró a catch - Error en contrato " + numContrato + " " + ex.Message);
                registroLog.total_documentos = 0;
                registroLog.documentos_enviados = 0;
                registroLog.documentos_con_error = 1;
                facturacion.insertaRegistroDeLogs(registroLog);
                continue;
            }
        }

        for (int i = 0; i < dtIngresosDiferidos.Rows.Count; i++)
        {
            try
            {
                LogHelper.WriteLog("Entra en for de Intereses por Devengar");
                LogHelper.WriteLog("Cantidad de filas : " + dtInteresesPorDevengar.Rows.Count);

                int codigoSII = 0;
                string tipoDocumento = string.Empty;

                string tipoIngreso = dtIngresosDiferidos.Rows[i]["TIPO_INGRESO"]?.ToString() ?? "";

                numContrato = dtIngresosDiferidos.Rows[i]["NUM_CONTRATO"]?.ToString() ?? "";
                if (tipoIngreso == "Venta Nicho Upgrade")
                {
                    numero_contrato = numContrato.Substring(0, numContrato.Length - 3);
                }
                else
                {
                    numero_contrato = numContrato;
                }

                string numComprobante = dtIngresosDiferidos.Rows[i]["NUM_COMPROBANTE"]?.ToString() ?? "";
                DateTime fechaIngreso = Convert.ToDateTime(dtIngresosDiferidos.Rows[i]["FECHA_INGRESO"].ToString());
                DateTime fechaVcto = Convert.ToDateTime(dtIngresosDiferidos.Rows[i]["FECHA_VCTO"].ToString());

                var valorMontoFac = dtIngresosDiferidos.Rows[i]["INTERES_DIFERIDO"];
                decimal? montoFacturar = valorMontoFac == DBNull.Value || string.IsNullOrWhiteSpace(valorMontoFac?.ToString()) ? null : Convert.ToDecimal(valorMontoFac);

                string nombre = dtIngresosDiferidos.Rows[i]["NOMBRE_CLIENTE"]?.ToString() ?? "";
                string apellidos = dtIngresosDiferidos.Rows[i]["APELLIDOS_CLIENTE"]?.ToString() ?? "";
                string rut = dtIngresosDiferidos.Rows[i]["RUT"]?.ToString() ?? "";

                var numCuota = dtIngresosDiferidos.Rows[i]["NUM_CUOTA"];
                numero_cuota = numCuota == DBNull.Value || string.IsNullOrWhiteSpace(numCuota?.ToString()) ? (int?)null : Convert.ToInt32(numCuota);
                int idTipoIngreso = int.Parse(dtIngresosDiferidos.Rows[i]["ID_TIPO_INGRESO"].ToString());

                var td = retornaTipoDocumento(tipoIngreso!);
                codigoSII = td.codigoSII;
                tipoDocumento = td.documentoSII;

                LogHelper.WriteLog("Tipo de Ingreso : " + tipoIngreso);
                LogHelper.WriteLog("Codigo SII - Tipo Documento : " + tipoDocumento);

                if (rut != "" || !String.IsNullOrEmpty(rut))
                {
                    //si rut viene con puntos se quitan 
                    rut = rut.Replace(".", "").Trim();
                    //si no contiene puntos ni guion, se debe formatear
                    if (rut.Contains("-")) { }
                    else
                    {
                        rut = rut + "-" + funciones.getDigitoVerificador(rut).ToString();
                        //rut = funciones.formatearRut(rut);
                    }
                }

                string direccionCompleta = dtIngresosDiferidos.Rows[i]["DIRECCION_COMPLETA"]?.ToString() ?? "";
                string telefono1 = dtIngresosDiferidos.Rows[i]["TELEFONO1"]?.ToString() ?? "";
                string telefono2 = dtIngresosDiferidos.Rows[i]["TELEFONO2"]?.ToString() ?? "";
                string email = dtIngresosDiferidos.Rows[i]["EMAIL"]?.ToString() ?? "";

                string nombreCompleto = nombre + " " + apellidos;
                //monto neto SII 34: 0 - SII 33: base imponible sin iva
                decimal montoNeto = 0;
                int iva = 0;
                decimal ivaDecimal = 0;
                decimal montoExento = 0;
                decimal montoTotal = 0;

                if (codigoSII == 34)
                {
                    montoNeto = 0;
                    montoExento = montoFacturar ?? 0;
                    montoTotal = montoFacturar ?? 0;
                }
                else if (codigoSII == 33)
                {
                    montoNeto = montoFacturar ?? 0;
                    ivaDecimal = montoNeto * 0.19m; //m --> es decimal, indica que 0.19m es decimal
                    iva = (int)Math.Round(ivaDecimal, 0);
                    montoExento = 0;
                    montoTotal = montoNeto + iva;
                }

                respuestaJsonDTEmite = armarJson(1, codigoSII, rut, nombreCompleto, direccionCompleta, "", montoNeto, iva, montoExento, montoTotal, 1,
                                                    fechaVcto, numContrato, tipoIngreso, fechaIngreso);

                DataTable respuesta_Api = ConsumirApiDTEMite(respuestaJsonDTEmite);

                bool insertOK = false;
                bool esError = respuesta_Api.Columns.Contains("Mensaje") && respuesta_Api.Columns.Contains("Status");
                bool actualizaOK = false;

                EstadoEnvioFacturacion estadoEnvioFacturacion = new EstadoEnvioFacturacion();
                estadoEnvioFacturacion.num_contrato = numContrato;

                if (esError)
                {
                    totalDoctosConErrorAlEnviar++;
                    ResultadoFacturacionDTO resultadoFacturacionDTO = new ResultadoFacturacionDTO();
                    resultadoFacturacionDTO.numero_contrato = numero_contrato;  //numContrato;
                    resultadoFacturacionDTO.status = respuesta_Api.Rows[0]["Status"].ToString();
                    resultadoFacturacionDTO.mensaje = respuesta_Api.Rows[0]["Mensaje"].ToString();
                    resultadoFacturacionDTO.fecha = DateTime.Now;
                    insertOK = facturacion.insertResultadoFacturacionBoletaFactura(resultadoFacturacionDTO);

                    LogHelper.WriteLog("Respuesta Api DTEmite : status - " + respuesta_Api.Rows[0]["Status"].ToString() + " mensaje - " + respuesta_Api.Rows[0]["Mensaje"].ToString());

                    /*AQUI ACTUALIZO EL CONTRATO*/
                    estadoEnvioFacturacion.estado_envio = 1;
                    estadoEnvioFacturacion.num_folio = 0;
                    estadoEnvioFacturacion.num_cuota = numero_cuota;
                    estadoEnvioFacturacion.tipo_ingreso = idTipoIngreso;
                    actualizaOK = facturacion.actualizaResultadoFacturacionIngresoDif(estadoEnvioFacturacion);

                    if (insertOK == false) { }
                }
                else
                {
                    totalDoctosEnviadosOK++;
                    /*INSERTO UN REGISTRO EN TABLA DE RESULTADO FACTURACION PARA LOS CASOS QUE FALLARON EN EL 
                     PRIMER ENVIO
                     */
                    ResultadoFacturacionDTO resultadoFacturacionDTO = new ResultadoFacturacionDTO();
                    resultadoFacturacionDTO.numero_contrato = numContrato;
                    resultadoFacturacionDTO.status = "";
                    resultadoFacturacionDTO.mensaje = "";
                    resultadoFacturacionDTO.fecha = DateTime.Now;
                    insertOK = facturacion.insertResultadoFacturacionBoletaFactura(resultadoFacturacionDTO);

                    foreach (DataRow dtRow in respuesta_Api.Rows)
                    {
                        int folio = int.Parse(dtRow["Folio"].ToString());
                        string linkPdf = dtRow["LinkPDF"].ToString();
                        string linkPDFCedible = dtRow["LinkPDFCedible"].ToString();
                        int ultimoID = 0;

                        LogHelper.WriteLog("Respuesta Api DTEmite OK : folio - " + int.Parse(dtRow["Folio"].ToString()) + " linkPdf - " + dtRow["LinkPDF"].ToString());

                        BoletaFacturaDTO boletaFacturaDTO = new BoletaFacturaDTO();
                        boletaFacturaDTO.rut_cliente = rut;
                        boletaFacturaDTO.nombre_cliente = nombreCompleto;
                        boletaFacturaDTO.numero_folio = folio;
                        boletaFacturaDTO.numero_contrato = numContrato;
                        boletaFacturaDTO.numero_comprobante = numComprobante;
                        boletaFacturaDTO.fecha_contrato = fechaIngreso;
                        boletaFacturaDTO.fecha_emision = DateTime.Now;
                        boletaFacturaDTO.usuario = "Sistemas";
                        boletaFacturaDTO.tipo_documento = tipoDocumento;
                        boletaFacturaDTO.tipo_contrato = tipoIngreso;
                        boletaFacturaDTO.monto = (int)montoTotal;
                        boletaFacturaDTO.exento = (int)montoExento;
                        boletaFacturaDTO.neto = (int)montoNeto;
                        boletaFacturaDTO.iva = iva;
                        boletaFacturaDTO.link_documento = linkPdf;
                        boletaFacturaDTO.folio_referencia = folio;
                        boletaFacturaDTO.razon_referencia = "";
                        boletaFacturaDTO.correo_cliente = email;
                        //AQUI VER QUE TELEFONO DEJAR 
                        long telefono_1 = 0;
                        if (telefono1 == string.Empty)
                        {
                            telefono_1 = 0;
                        }
                        else
                        {
                            telefono_1 = long.Parse(telefono1);
                        }

                        boletaFacturaDTO.telefono_cliente = telefono_1;
                        //comentado porq esta apuntando a producción
                        ultimoID = facturacion.insertDatosFacturacionBoletaFactura(boletaFacturaDTO);

                        if (ultimoID > 0)
                        {
                            /*AQUI ACTUALIZO EL CONTRATO*/
                            estadoEnvioFacturacion.num_contrato = numero_contrato;
                            estadoEnvioFacturacion.estado_envio = 2;
                            estadoEnvioFacturacion.num_folio = folio;
                            estadoEnvioFacturacion.num_cuota = numero_cuota;
                            estadoEnvioFacturacion.tipo_ingreso = idTipoIngreso;
                            actualizaOK = facturacion.actualizaResultadoFacturacionIngresoDif(estadoEnvioFacturacion);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                totalDoctosConErrorAlEnviar++;

                registroLog.mensaje = $"Error en contrato {numContrato}: {ex.Message}";
                LogHelper.WriteLog("Entró a catch - Error en contrato " + numContrato + " " + ex.Message);
                registroLog.total_documentos = 0;
                registroLog.documentos_enviados = 0;
                registroLog.documentos_con_error = 1;
                facturacion.insertaRegistroDeLogs(registroLog);
                continue;
            }
        }

        /*REGISTRO EN LOG DE DOCUMENTOS ENVIADOS O DOCTOS CON ERROR AL ENVIAR*/
        registroLog.mensaje = "Termino proceso de facturacion";
        registroLog.total_documentos = totalIntereses_Ingresos;
        registroLog.documentos_enviados = totalDoctosEnviadosOK;
        registroLog.documentos_con_error = totalDoctosConErrorAlEnviar;
        facturacion.insertaRegistroDeLogs(registroLog);

        string resumen = $@"<b>Proceso de facturación finalizado</b><br>
        Total documentos: {totalIntereses_Ingresos}<br>
        Enviados OK: {totalDoctosEnviadosOK}<br>
        Con Error: {totalDoctosConErrorAlEnviar}<br>
        Hora Término: {DateTime.Now:HH:mm:ss}
        ";

        string[] destinatario = { "informatica@cmetropolitano.cl" };
        enviar_mail.enviarMail(resumen, "Proceso de Facturación Automática", destinatario, null); 

    }
    catch(Exception ex)
    {
        registroLog.mensaje = $"ERROR general en ProcesarInteresesEIngresos: {ex.Message}";
        registroLog.total_documentos = 0;
        registroLog.documentos_enviados = 0;
        registroLog.documentos_con_error = 0;
        facturacion.insertaRegistroDeLogs(registroLog);
    }


    Console.WriteLine("Terminando proceso de facturación...");
}
TipoDocumentoDTO retornaTipoDocumento(string tipoIngreso)
{
    int codigoSII = 0;
    string tipoDocumento = string.Empty;

    //factura exenta
    if (tipoIngreso == "Ingreso de Nichos" || 
        tipoIngreso == "Ingreso de Patios" || 
        tipoIngreso == "Venta Nicho Upgrade" || 
        tipoIngreso == "Venta Bovedas" ||
        tipoIngreso == "Venta Bovedas Premium" ||
        tipoIngreso == "Venta Sepultura en Tierra")
    {
        codigoSII = 34;
        tipoDocumento = "Factura Exenta";
    }
    //factura afecta
    else if (tipoIngreso == "Venta Revestimiento")
    {
        codigoSII = 33;
        tipoDocumento = "Factura Electrónica"; //Factura afecta
    }
    else
    {
        codigoSII = 0;
        tipoDocumento = "No se encontro tipo de documento";
    }
    return new TipoDocumentoDTO(codigoSII, tipoDocumento);
}

#region ARMAR JSON 
string armarJson(int sistema, int TipoDTE, string rutCliente, string nombreCliente, string direccionCliente, string comunaCliente,
                 decimal neto, int iva, decimal exento, decimal total, int formaPago, DateTime fechaVencimiento, string numContrato,
                 string descripcion, DateTime fechaIngreso)
{

    string rutEmisor = "";
    string json = @"{" + "\n";
    DateTime fechaEmision = DateTime.Now;
    string fechaEmi = string.Empty;
    string fechaVcto = string.Empty;

    fechaEmision = Convert.ToDateTime(fecha);
    fechaEmi = fechaEmision.ToString("yyyy/MM/dd");
    fechaVcto = fechaVencimiento.ToString("yyyy/MM/dd");

    if (direccionCliente.Length == 0 || comunaCliente.Length == 0)
    {
        direccionCliente = "Sin Dirección Registrada";
        comunaCliente = "Santiago";
    }

    if (sistema == 1)
    {
        json += @"    ""Sistema"": { " + "\n" +
                @"        ""nombre"": ""cmprueba"", " + "\n" +
                @"        ""rut"": ""25242322-2"", " + "\n" +
                @"        ""usuario"": ""integrado_cmprueba"", " + "\n" +
                @"        ""clave"": ""Y21wcnVlYmEyMDIz="" " + "\n" +
                @"    }, " + "\n";

        rutEmisor = "25242322-2";
    }
    else if (sistema == 2)
    {
        json += @"    ""Sistema"": { " + "\n" +
                @"        ""nombre"": ""cmetropolitano"", " + "\n" +
                @"        ""rut"": ""80897600-5"", " + "\n" +
                @"        ""usuario"": ""integrado_cmetropolitano"", " + "\n" +
                @"        ""clave"": ""Y21ldHJvcG9saXRhbm8yMDIy="" " + "\n" +
                @"    }, " + "\n";

        rutEmisor = "80897600-5";
    }

    json += @"    ""Documento"": { " + "\n" +
            @"        ""Encabezado"": { " + "\n" +
            @"            ""IdDoc"": { " + "\n" +
            @"                ""TipoDTE"": " + "\"" + TipoDTE + "\"" + @", " + "\n" +
            @"                ""Folio"": ""0"", " + "\n" +
            @"                ""FchEmis"": " + "\"" + fechaEmi + "\"" + @", " + "\n" +
            @"                ""FchVenc"": " + "\"" + fechaVcto + "\"" + @", " + "\n";

    //if (formaPago == 0)
    json += @"                ""FmaPago"": ""1"", " + "\n";
    //else if (formaPago > 0)
    //  json += @"                ""FmaPago"": ""2"", " + "\n";

    json += @"                ""MntBruto"": ""2"" " + "\n" +
            @"            }, " + "\n" +
            @"            ""Emisor"": { " + "\n" +
            @"                ""RUTEmisor"": " + "\"" + rutEmisor + "\"" + @", " + "\n" +
            @"                ""RznSocEmisor"": ""CEMENTERIO METROPOLITANO LTDA."", " + "\n" +
            @"                ""GiroEmisor"": ""Servicios de Cementerios"", " + "\n" +
            @"                ""DirOrigen"": ""Av. José Joaquín Prieto #8521"", " + "\n" +
            @"                ""CmnaOrigen"": ""LO ESPEJO"", " + "\n" +
            @"                ""CiudadOrigen"": ""SANTIAGO""" + "\n" +
            @"            }," + "\n" +
            @"            ""Receptor"": { " + "\n" +
            @"                ""RUTRecep"": " + "\"" + rutCliente + "\"" + @", " + "\n" +
            @"                ""CdgIntRecep"": ""1000215-220"", " + "\n" +
            @"                ""RznSocRecep"": " + "\"" + nombreCliente + "\"" + @", " + "\n" +
            @"                ""CorreoRecep"": ""sistemascm@cmetropolitano.cl"", " + "\n" +
            @"                ""Contacto"": ""sistemascm@cmetropolitano.cl"", " + "\n" +
            @"                ""DirRecep"": " + "\"" + direccionCliente + "\"" + @", " + "\n" +
            @"                ""CmnaRecep"": " + "\"" + comunaCliente + "\"" + @", " + "\n" +
            @"                ""CiudadRecep"": ""SANTIAGO"" " + "\n" +
            @"            }, " + "\n" +
            @"            ""Totales"": { " + "\n" +
            @"                ""MntNeto"": " + "\"" + neto.ToString() + "\"" + @", " + "\n" +
            @"                ""MntExe"": " + "\"" + exento.ToString() + "\"" + @", " + "\n";

    if (TipoDTE != 34 && TipoDTE != 41)
        json += @"                ""TasaIVA"": ""19"", " + "\n";

    json += @"                ""IVA"": " + "\"" + iva.ToString() + "\"" + @", " + "\n" +
            @"                ""MntTotal"": " + "\"" + total.ToString() + "\"" + @" " + "\n" +
            @"            } " + "\n" +
            @"        }, " + "\n" +
            @"        ""Detalle"": [ " + "\n";

    /*AQUI VA EL DETALLE, VER QUIENES NO LLEVAN DETALLE PARA VALIDAR*/
    json += @"            { " + "\n" +
            @"                ""NroLinDet"": " + "\"" + 1 + "\"" + @", " + "\n" +
            @"                ""CdgItem"": { " + "\n" +
            @"                    ""TpoCodigo"": ""INT1"", " + "\n" +
            @"                    ""VlrCodigo"": " + "\"" + numContrato + "\"" + @" " + "\n" +
            @"                }, " + "\n";

    if (TipoDTE == 34 || TipoDTE == 41)
        json += @"                ""IndExe"": ""1"" " + @", " + "\n";
    json += @"                ""NmbItem"": " + "\"" + descripcion + "\"" + @", " + "\n" +
            @"                ""QtyItem"": " + "\"" + 1 + "\"" + @", " + "\n" +
            @"                ""PrcItem"": " + "\"" + total + "\"" + @", " + "\n" +
            @"                ""MontoItem"": " + "\"" + total + "\"" + @" " + "\n" +
            @"            }";



    json += @"        ] " + "\n" +
            @"    } " + "\n" +
            @"}";
    return json;
}

#endregion

#region CONSUMIR API DTEMITE
DataTable ConsumirApiDTEMite(string vJson)
{
    //var client = new RestClient("https://www.dtemite.cl/sistema/Backend/WsMaster/ApiIntegracionController.php/Api/Documento");
    var client = new RestClient("https://sistema.dtemite.cl/sistema/Backend/WsMaster/ApiIntegracionController.php/Api/Documento"); //UPDATE 09-04-2024 SEGÚN CORREO RECIBIDO POR DTEMITE
    DataTable dtRespuesta = new DataTable();
    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
    //client.Timeout = -1;
    var request = new RestRequest();
    string retorno = "";
    RestResponse response;

    try
    {
        request = new RestRequest("", Method.Post);
        request.AddHeader("Content-Type", "application/json");
        request.AddHeader("Cookie", "PHPSESSID=mn4qceb132pgqe3d469r50pkj4");
        request.AddParameter("application/json", vJson, ParameterType.RequestBody);
        response = client.Execute(request);
        retorno = response.Content;

        if (!response.IsSuccessful || string.IsNullOrWhiteSpace(response.Content))
        {
            ApiErrorResponse error = null;

            try
            {
                error = JsonConvert.DeserializeObject<ApiErrorResponse>(response.Content);
            }
            catch {
                error = new ApiErrorResponse
                {
                    status = "ERROR",
                    mensaje = response.Content,
                    detalle = $"HTTP: {response.StatusCode} - {response.StatusDescription}"
                }; 
            }

            dtRespuesta = new DataTable();
            dtRespuesta.Columns.Add("status");
            dtRespuesta.Columns.Add("mensaje");
            dtRespuesta.Columns.Add("detalle");

            var err = dtRespuesta.NewRow();
            err["status"] = error.status;
            err["mensaje"] = error.mensaje;
            err["detalle"] = error.detalle;
            dtRespuesta.Rows.Add(err);

            return dtRespuesta;
        }

        //DT_Respuesta = Capa_Negocio.Utilidades.FuncionesBO.ConvertJsonToDataSet(retorno).Tables[0];
        //dtRespuesta = JsonConvert.DeserializeObject<DataTable>(response.Content);

        string json = response.Content; // aquí ya sabemos que NO es null
        var dte = JsonConvert.DeserializeObject<DteEmisionResponse>(json);

        dtRespuesta.Columns.Add("Folio");
        dtRespuesta.Columns.Add("TipoDTE");
        dtRespuesta.Columns.Add("LinkPDF");
        dtRespuesta.Columns.Add("LinkPDFCedible");

        var row = dtRespuesta.NewRow();
        row["Folio"] = dte.Folio;
        row["TipoDTE"] = dte.TipoDTE;
        row["LinkPDF"] = dte.LinkPDF;
        row["LinkPDFCedible"] = dte.LinkPDFCedible;
        dtRespuesta.Rows.Add(row);
    }
    catch (Exception)
    {
        dtRespuesta = null;
    }

    return dtRespuesta;
}
#endregion

#region GENERA .TXT DE LOGS 

#endregion